using System.Data;
using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.TablePanorama;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace ECafe.Application.Services.TablePanoramas;

public sealed partial class TablePanoramaManager
{
    public Task<TablePanoramaReceipt> SettingAsync(int restaurantId, TablePanoramaSettingRequest request, CancellationToken token)
        => MutateAsync(restaurantId, null, "setting", request.RequestId, request.ExpectedVersion, request.Enabled, null, token);

    public Task<TablePanoramaReceipt> SaveAsync(int restaurantId, int tableId, TablePanoramaSaveRequest request, CancellationToken token)
        => MutateAsync(restaurantId, tableId, "save", request.RequestId, request.ExpectedVersion, null, request.ImageFileId, token);

    public Task<TablePanoramaReceipt> DeleteAsync(int restaurantId, int tableId, TablePanoramaDeleteRequest request, CancellationToken token)
        => MutateAsync(restaurantId, tableId, "delete", request.RequestId, request.ExpectedVersion, null, null, token);

    public async Task<TablePanoramaReceipt> ByRequestAsync(int restaurantId, Guid requestId, CancellationToken token)
    {
        var actor = await access.RequireAdminAsync(token);
        var row = await operations.Query(value => value.ActorUserId == actor && value.RequestId == requestId &&
            value.RestaurantId == restaurantId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.TablePanoramaRequestNotFound);
        await access.RequireAdminAsync(token);
        return Receipt(row);
    }

    /// <summary>Eyni actor/UUID niyyətini dəyişməz saxlayır; media emalını kilidlərdən əvvəl, DB bağlamasını atomik yerinə yetirir.</summary>
    private async Task<TablePanoramaReceipt> MutateAsync(int restaurantId, int? tableId, string kind,
        Guid requestId, int expectedVersion, bool? enabled, int? imageFileId, CancellationToken token)
    {
        var actor = await access.RequireAdminAsync(token);
        if (restaurantId <= 0 || requestId == Guid.Empty || expectedVersion < 0 || tableId is <= 0 ||
            kind == "save" && imageFileId is not > 0 || kind == "setting" && expectedVersion < 1)
            throw new BadRequestException(ErrorCode.TablePanoramaInvalid);
        var body = JsonSerializer.Serialize(new { restaurantId, tableId, kind, expectedVersion, enabled, imageFileId });
        var previous = await ReplayAsync(actor, requestId, body, token);
        if (previous is not null) return previous;
        var inspected = imageFileId.HasValue ? await media.InspectAsync(imageFileId.Value, token) : null;
        await using var transaction = await transactions.BeginTransactionAsync(IsolationLevel.ReadCommitted, token);
        await sessions.AcquireUserLockAsync(actor);
        await restaurants.AcquireScheduleLockAsync(restaurantId, token);
        if (tableId.HasValue) await tables.AcquireWriteLockAsync(restaurantId, tableId.Value, token);
        await access.RequireAdminAsync(token);
        previous = await ReplayAsync(actor, requestId, body, token);
        if (previous is not null)
        {
            await transaction.CommitAsync(token);
            return previous;
        }

        var restaurant = await restaurants.QueryTracked(row => row.Id == restaurantId).SingleOrDefaultAsync(token)
            ?? throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
        int version;
        bool? hasPanorama = null;
        if (kind == "setting")
        {
            if (restaurant.TablePanoramaVersion != expectedVersion) throw new BusinessRuleException(ErrorCode.TablePanoramaChanged);
            if (restaurant.TablePanoramaEnabled != enabled)
            {
                if (restaurant.TablePanoramaVersion == int.MaxValue) throw new BadRequestException(ErrorCode.TablePanoramaInvalid);
                restaurant.TablePanoramaEnabled = enabled!.Value;
                restaurant.TablePanoramaVersion++;
            }
            version = restaurant.TablePanoramaVersion;
        }
        else
        {
            if (!await tables.Query(row => row.Id == tableId && row.RestaurantId == restaurantId).AnyAsync(token))
                throw new NotFoundException(ErrorCode.TablePanoramaNotFound);
            var row = await panoramas.QueryTracked(value => value.TableId == tableId).SingleOrDefaultAsync(token);
            if ((row?.Version ?? 0) != expectedVersion) throw new BusinessRuleException(ErrorCode.TablePanoramaChanged);
            var changed = (row?.FileId ?? null) != imageFileId;
            if (changed)
            {
                if (row?.Version == int.MaxValue) throw new BadRequestException(ErrorCode.TablePanoramaInvalid);
                if (inspected is not null) await media.AttachAsync(inspected, actor, token);
                if (row is null)
                {
                    row = new TablePanorama { TableId = tableId!.Value };
                    await panoramas.Add(row);
                }
                row.FileId = imageFileId;
                row.Width = inspected?.Width;
                row.Height = inspected?.Height;
                row.Version++;
            }
            version = row?.Version ?? 0;
            hasPanorama = row?.FileId != null;
        }

        await access.RequireAdminAsync(token);
        var result = new TablePanoramaOperation
        {
            ActorUserId = actor, RequestId = requestId, RestaurantId = restaurantId, TableId = tableId,
            Kind = kind, Body = body, Version = version, Enabled = enabled, HasPanorama = hasPanorama,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        await operations.Add(result);
        await audit.Add(new Domain.Entities.AuditLog
        {
            UserId = actor, ActorRoleId = (int)RoleCode.SuperAdmin, EntityName = AuditEntityTypes.Table,
            EntityId = tableId ?? restaurantId, Action = AuditActions.TablePanoramaChanged, OccurredAt = result.CreatedAt,
            Metadata = JsonSerializer.Serialize(new { restaurantId, tableId, kind, version, enabled, hasPanorama })
        });
        try { await operations.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { throw new BusinessRuleException(ErrorCode.TablePanoramaChanged); }
        await transaction.CommitAsync(token);
        return Receipt(result);
    }

    /// <summary>Tətbiq edilmiş tarixi cavabı cari versiya/şəkildən ayırır; başqa body ilə eyni UUID-ni konflikt sayır.</summary>
    private async Task<TablePanoramaReceipt?> ReplayAsync(int actor, Guid requestId, string body, CancellationToken token)
    {
        var row = await operations.Query(value => value.ActorUserId == actor && value.RequestId == requestId).SingleOrDefaultAsync(token);
        if (row is null) return null;
        if (row.Body != body) throw new BusinessRuleException(ErrorCode.TablePanoramaRequestConflict);
        await access.RequireAdminAsync(token);
        return Receipt(row);
    }

    /// <summary>Receipt-ə köhnə fayl URL-i və media tokeni daşımadan yalnız tətbiq edilmiş nəticəni proyeksiya edir.</summary>
    private static TablePanoramaReceipt Receipt(TablePanoramaOperation row)
        => new(row.RequestId, row.Kind, row.RestaurantId, row.TableId, row.Version, row.Enabled, row.HasPanorama);
}
