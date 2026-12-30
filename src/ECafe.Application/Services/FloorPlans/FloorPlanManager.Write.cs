using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.FloorPlans;
using ECafe.Application.Services.FileValidation;
using ECafe.Application.Services.ImageProcessing.Abstract;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.FloorPlans;

public sealed partial class FloorPlanManager
{
    private const string Setting = "setting";
    private const string Replace = "replace";
    private const string Points = "points";
    private const string Delete = "delete";

    public Task<FloorPlanReceipt> SetAsync(int restaurantId, FloorPlanSettingRequest body, CancellationToken token)
        => MutateAsync(restaurantId, Setting, body.RequestId, body.ExpectedVersion, body.Enabled, null, null, token);

    public Task<FloorPlanReceipt> ReplaceAsync(int restaurantId, Guid requestId, int expectedVersion, IFormFile? image, CancellationToken token)
    {
        if (image is null) throw new BadRequestException(ErrorCode.FloorPlanInvalid);
        return MutateAsync(restaurantId, Replace, requestId, expectedVersion, null, image, null, token);
    }

    public Task<FloorPlanReceipt> SetPointsAsync(int restaurantId, FloorPlanPointsRequest body, CancellationToken token)
        => MutateAsync(restaurantId, Points, body.RequestId, body.ExpectedVersion, null, null,
            FloorPlanGeometry.Validate(body.Points), token);

    public Task<FloorPlanReceipt> DeleteAsync(int restaurantId, FloorPlanDeleteRequest body, CancellationToken token)
        => MutateAsync(restaurantId, Delete, body.RequestId, body.ExpectedVersion, null, null, null, token);

    public async Task<FloorPlanReceipt> ByRequestAsync(int restaurantId, Guid requestId, bool manager, CancellationToken token)
    {
        var actor = await RequireWriterAsync(restaurantId, manager, token);
        var receipt = await operations.Query(row => row.ActorUserId == actor && row.RequestId == requestId &&
            row.RestaurantId == restaurantId && (row.Kind == Setting) == !manager).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.FloorPlanRequestNotFound);
        await RequireWriterAsync(restaurantId, manager, token);
        return Receipt(receipt);
    }

    /// <summary>Restoran kilidi içində versiyanı və canlı yazı icazəsini yoxlayır; plan, nöqtələr və receipt atomik saxlanır.</summary>
    private async Task<FloorPlanReceipt> MutateAsync(int restaurantId, string kind, Guid requestId, int expectedVersion,
        bool? enabled, IFormFile? upload, FloorPlanPoint[]? points, CancellationToken token)
    {
        if (restaurantId <= 0 || requestId == Guid.Empty || expectedVersion < 0)
            throw new BadRequestException(ErrorCode.FloorPlanInvalid);
        var manager = kind != Setting;
        var actor = await RequireWriterAsync(restaurantId, manager, token);
        var fileHash = upload is null ? null : await HashUploadAsync(upload, token);
        var intent = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { restaurantId, kind, expectedVersion, enabled, fileHash, points })));
        var raster = upload is null ? null : await PrepareReplacementAsync(restaurantId, actor, requestId, expectedVersion, intent, upload, token);
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await sessions.AcquireUserLockAsync(actor);
        await restaurants.AcquireScheduleLockAsync(restaurantId, token);
        await RequireWriterAsync(restaurantId, manager, token);
        var previous = await ReplayAsync(actor, requestId, intent, token);
        if (previous is not null)
        {
            await transaction.CommitAsync(token);
            return Receipt(previous);
        }

        if (!await restaurants.Query(row => row.Id == restaurantId).AnyAsync(token))
            throw new NotFoundException(ErrorCode.RestaurantNotFound);
        var plan = await plans.QueryTracked(row => row.RestaurantId == restaurantId).SingleOrDefaultAsync(token);
        if (manager && plan?.Enabled != true) throw new BusinessRuleException(ErrorCode.FloorPlanDisabled);
        if (manager && !await packageAccess.AllowsFloorPlanAsync(restaurantId, token))
            throw new BusinessRuleException(ErrorCode.FloorPlanDisabled);
        if ((plan?.Version ?? 0) != expectedVersion) throw new BusinessRuleException(ErrorCode.FloorPlanChanged);
        var hasPlan = await images.Query(row => row.RestaurantId == restaurantId).AnyAsync(token);
        var newVersion = plan?.Version ?? 0;
        var newEnabled = plan?.Enabled ?? false;
        var changed = kind switch
        {
            Setting => newEnabled != enabled,
            Delete => hasPlan,
            _ => true
        };
        if (changed)
        {
            if (newVersion == int.MaxValue) throw new BusinessRuleException(ErrorCode.FloorPlanChanged);
            if (plan is null)
            {
                plan = new RestaurantFloorPlan { RestaurantId = restaurantId };
                await plans.Add(plan);
            }
            hasPlan = await ApplyAsync(plan, kind, enabled, raster, points, hasPlan, token);
            newEnabled = plan.Enabled;
            newVersion = ++plan.Version;
        }

        var receipt = new FloorPlanOperation
        {
            ActorUserId = actor, RequestId = requestId, RestaurantId = restaurantId, Kind = kind, Fingerprint = intent,
            Version = newVersion, Enabled = newEnabled, HasPlan = hasPlan, CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        await operations.Add(receipt);
        if (changed)
            await audit.Add(new Domain.Entities.AuditLog
            {
                UserId = actor, RestaurantId = restaurantId, ActorRoleId = (int)(manager ? RoleCode.Manager : RoleCode.SuperAdmin),
                EntityName = "Restaurant", EntityId = restaurantId, Action = AuditActions.FloorPlanChanged, OccurredAt = receipt.CreatedAt,
                Metadata = JsonSerializer.Serialize(new { kind, newVersion, newEnabled, hasPlan })
            });
        await RequireWriterAsync(restaurantId, manager, token);
        token.ThrowIfCancellationRequested();
        try { await operations.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw new BusinessRuleException(ErrorCode.FloorPlanChanged); }
        await transaction.CommitAsync(token);
        return Receipt(receipt);
    }

    /// <summary>Yazı növünün canlı profilini yoxlayır; menecer üçün restoranın aktiv müqaviləsini də saxlayır.</summary>
    private async Task<int> RequireWriterAsync(int restaurantId, bool manager, CancellationToken token)
    {
        if (!manager) return await access.RequireAdminAsync(token);
        var actor = await access.RequireManagerAsync(restaurantId, writing: true, token);
        await RequireEligibleRestaurantAsync(restaurantId, token);
        return actor;
    }

    /// <summary>Eyni UUID ilə tamamlanan niyyəti saxlayır; fərqli niyyət üçün heç nə dəyişmir.</summary>
    private async Task<FloorPlanOperation?> ReplayAsync(int actor, Guid requestId, string intent, CancellationToken token)
    {
        var row = await operations.Query(value => value.ActorUserId == actor && value.RequestId == requestId).SingleOrDefaultAsync(token);
        if (row is not null && row.Fingerprint != intent)
            throw new BusinessRuleException(ErrorCode.FloorPlanRequestConflict);
        return row;
    }

    /// <summary>Köhnə nəticənin yoxlanmasını və yanlış versiyanı bahalı dekoddan əvvəl ayırır.</summary>
    private async Task<FloorPlanRaster?> PrepareReplacementAsync(int restaurantId, int actor, Guid requestId, int expectedVersion,
        string intent, IFormFile file, CancellationToken token)
    {
        if (await ReplayAsync(actor, requestId, intent, token) is not null) return null;
        var state = await plans.Query(row => row.RestaurantId == restaurantId)
            .Select(row => new { row.Enabled, row.Version }).SingleOrDefaultAsync(token);
        if (state?.Enabled != true) throw new BusinessRuleException(ErrorCode.FloorPlanDisabled);
        if (!await packageAccess.AllowsFloorPlanAsync(restaurantId, token))
            throw new BusinessRuleException(ErrorCode.FloorPlanDisabled);
        if (state.Version != expectedVersion) throw new BusinessRuleException(ErrorCode.FloorPlanChanged);
        return await imageProcessor.PrepareFloorPlanAsync(file, token);
    }

    /// <summary>Şəkil ölçüsünü yoxlayıb eyni UUID üçün orijinal faylın sabit izini hesablayır.</summary>
    private static async Task<string> HashUploadAsync(IFormFile file, CancellationToken token)
    {
        var policy = FloorPlanMediaPolicy.Create();
        FileUploadValidation.EnsureSizeIsAllowed(file.Length, policy);
        var mime = FileUploadValidation.ValidateFileNameAndContentType(file.FileName, file.ContentType, policy);
        await using var stream = file.OpenReadStream();
        return mime + ":" + Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
    }

    /// <summary>Bağlama zamanı planı saxlayır; əvəzləmə və silmə köhnə koordinatları yalnız uğurlu əməliyyatda təmizləyir.</summary>
    private async Task<bool> ApplyAsync(RestaurantFloorPlan plan, string kind, bool? enabled, FloorPlanRaster? raster,
        FloorPlanPoint[]? points, bool hasPlan, CancellationToken token)
    {
        var restaurantId = plan.RestaurantId;
        var scopedMarkers = markers.Query(row => row.RestaurantId == restaurantId);
        switch (kind)
        {
            case Setting:
                plan.Enabled = enabled!.Value;
                return hasPlan;
            case Replace:
                if (raster is null) throw new BusinessRuleException(ErrorCode.FloorPlanChanged);
                var image = await images.QueryTracked(row => row.RestaurantId == restaurantId).SingleOrDefaultAsync(token);
                if (image is null) image = await images.Add(new() { RestaurantId = restaurantId });
                image.Raster = raster.Bytes;
                image.ContentType = raster.ContentType;
                image.Width = raster.Width;
                image.Height = raster.Height;
                await scopedMarkers.ExecuteDeleteAsync(token);
                return true;
            case Delete:
                await scopedMarkers.ExecuteDeleteAsync(token);
                await images.Query(row => row.RestaurantId == restaurantId).ExecuteDeleteAsync(token);
                return false;
            case Points:
                if (!hasPlan) throw new NotFoundException(ErrorCode.FloorPlanNotFound);
                var ids = points!.Select(point => point.TableId).ToArray();
                if (ids.Length != 0 && await tables.Query(row => ids.Contains(row.Id) && row.RestaurantId == restaurantId && row.IsActive)
                    .CountAsync(token) != ids.Length)
                    throw new BadRequestException(ErrorCode.FloorPlanInvalid);
                await scopedMarkers.ExecuteDeleteAsync(token);
                if (points!.Length != 0)
                    await markers.AddRangeAsync(points.Select(point => new FloorPlanMarker
                        { RestaurantId = restaurantId, TableId = point.TableId, X = point.X, Y = point.Y }).ToArray());
                return true;
            default:
                throw new BadRequestException(ErrorCode.FloorPlanInvalid);
        }
    }

    /// <summary>Tarixi cavaba media baytlarını və ya public URL-i daxil etmir.</summary>
    private static FloorPlanReceipt Receipt(FloorPlanOperation row)
        => new(row.RequestId, row.RestaurantId, row.Version, row.Enabled, row.HasPlan);
}
