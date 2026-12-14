using System.Text.Json;
using ECafe.Api.Controllers;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Reservation;
using ECafe.Application.Services.Reservation.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ECafe.Tests;

public sealed class ReservationSelectionTests
{
    [Fact]
    public async Task UnknownCreationKeyWithoutProductsCannotBecomeAnUnrecoverableOrdinaryBooking()
    {
        await using var f = new ReservationSelectionFixture();
        var error = await Assert.ThrowsAsync<BadRequestException>(() => f.Service.FindCreationAsync(1,
            new CreateReservationRequest { TableId = 1, PeopleCount = 2, ReservedAt = DateTimeOffset.UtcNow.AddHours(1),
                PreselectionRequestId = Guid.NewGuid(), PreselectionItems = [] }, default));
        Assert.Equal(ErrorCode.PreselectionRequestInvalid, error.Code);
        Assert.Single(await f.Db.Reservations.ToListAsync());
    }

    [Fact]
    public async Task SavedSelectionRoundTripsSnapshotAndNoteWithoutUsingTheCurrentPrice()
    {
        await using var f = new ReservationSelectionFixture();
        var read = await f.Service.GetAsync(100, null, default);
        Assert.Equal(1, read.Revision);
        Assert.Equal("reduceOnly", read.Mode);
        Assert.True(read.StorageSupported);
        Assert.False(read.CanCreateSelection);
        Assert.False(read.CanConvertToOrder);
        Assert.Equal(500, read.MaxNoteLength);
        Assert.Equal("Latte", Assert.Single(read.Items).Name);
        Assert.Equal("Az sekerli", read.Items[0].Note);
        Assert.Equal(12, read.Items[0].InitialUnitPrice);
        Assert.Equal(36, read.CalculableTotal);
    }

    [Fact]
    public async Task SameRequestIsIdempotentButCannotCarryDifferentContents()
    {
        await using var f = new ReservationSelectionFixture();
        var request = Request(1, 2);
        var first = await f.Service.SaveAsync(100, request, default);
        Assert.Equal(2, first.AppliedRevision);
        Assert.Equal(2, first.Selection.Revision);
        var replay = await f.Service.SaveAsync(100, request, default);
        Assert.Equal(first.RequestId, replay.RequestId);
        Assert.Equal(first.AppliedRevision, replay.AppliedRevision);
        Assert.Equal(first.Selection.Items, replay.Selection.Items);
        Assert.Equal(2, await f.Db.ReservationSelectionRevisions.CountAsync());
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(100,
            request with { Items = [new(10, 1, "Az sekerli")] }, default));
        Assert.Equal(ErrorCode.PreselectionRequestConflict, error.Code);
        var operation = await f.Service.GetRequestAsync(100, request.RequestId, default);
        Assert.Equal(2, operation.AppliedRevision);
        Assert.Empty(await f.Db.Orders.ToListAsync());
        Assert.Empty(await f.Db.Payments.ToListAsync());
        Assert.Empty(await f.Db.InventoryMovements.ToListAsync());
    }

    [Fact]
    public async Task ReplayReportsTheAppliedRevisionAndTheLatestSelectionSeparately()
    {
        await using var f = new ReservationSelectionFixture();
        var first = Request(1, 2);
        await f.Service.SaveAsync(100, first, default);
        await f.Service.SaveAsync(100, Request(2, 1), default);
        var replay = await f.Service.SaveAsync(100, first, default);
        Assert.Equal(2, replay.AppliedRevision);
        Assert.Equal(3, replay.Selection.Revision);
        Assert.Equal(1, replay.Selection.Items[0].Quantity);
    }

    [Fact]
    public async Task StaleRevisionCannotOverwriteTheSavedReductionOrIncreaseBackToTheOldCount()
    {
        await using var f = new ReservationSelectionFixture();
        await f.Service.SaveAsync(100, Request(1, 1), default);
        var conflict = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(100, Request(1, 2), default));
        Assert.Equal(ErrorCode.PreselectionRevisionConflict, conflict.Code);
        var increase = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(100, Request(2, 3), default));
        Assert.Equal(ErrorCode.PreselectionDisabled, increase.Code);
        Assert.Equal(2, await f.Db.ReservationSelectionRevisions.CountAsync());
        Assert.Equal(1, (await f.Service.GetAsync(100, null, default)).Items[0].Quantity);
    }

    [Theory]
    [InlineData(10, 4, "Az sekerli")]
    [InlineData(11, 1, "Az sekerli")]
    [InlineData(10, 2, "new note")]
    public async Task ClosedSettingRejectsGrowthReplacementAndIndependentNoteEdits(int item, int quantity, string note)
    {
        await using var f = new ReservationSelectionFixture();
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(100,
            new(Guid.NewGuid(), 1, [new(item, quantity, note)]), default));
        Assert.Equal(ErrorCode.PreselectionDisabled, error.Code);
        Assert.Equal(1, await f.Db.ReservationSelectionRevisions.CountAsync());
    }

    [Fact]
    public async Task EmptySelectionDoesNotCancelReservationOrModifyItsDeposit()
    {
        await using var f = new ReservationSelectionFixture();
        var response = await f.Service.SaveAsync(100, new(Guid.NewGuid(), 1, []), default);
        Assert.Empty(response.Selection.Items);
        Assert.True(response.Selection.Active);
        Assert.Equal(0, response.Selection.CalculableTotal);
        var reservation = await f.Db.Reservations.SingleAsync();
        Assert.Equal(StatusIds.Reservation(ReservationStatus.Confirmed), reservation.StatusId);
        Assert.Equal(5, reservation.DepositAmount);
        Assert.Equal(2, await f.Db.ReservationSelectionRevisions.CountAsync());
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("deleted")]
    [InlineData("unavailable")]
    [InlineData("category")]
    [InlineData("otherRestaurant")]
    [InlineData("outOfStock")]
    public async Task RemovedProductsStayVisibleAndExcludedUntilExplicitlyRemoved(string kind)
    {
        await using var f = new ReservationSelectionFixture();
        var product = await f.Db.Items.SingleAsync();
        switch (kind)
        {
            case "inactive": product.IsActive = false; break;
            case "deleted": product.IsDeleted = true; break;
            case "unavailable": product.IsAvailable = false; break;
            case "category": (await f.Db.Categories.SingleAsync()).IsActive = false; break;
            case "otherRestaurant": product.RestaurantId = 2; break;
            case "outOfStock": product.StatusId = StatusIds.Item(ItemStatus.OutOfStock); break;
        }
        await f.Db.SaveChangesAsync();
        var read = await f.Service.GetAsync(100, null, default);
        Assert.True(Assert.Single(read.Items).Excluded);
        Assert.Null(read.Items[0].LineAmount);
        Assert.Equal(0, read.CalculableTotal);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(100, Request(1, 2), default));
        Assert.Equal(ErrorCode.PreselectionItemUnavailable, error.Code);
        var removed = await f.Service.SaveAsync(100, new(Guid.NewGuid(), 1, []), default);
        Assert.Empty(removed.Selection.Items);
        var history = await f.Service.HistoryAsync(100, null, 1, 20, default);
        Assert.Equal(2, history.TotalCount);
        Assert.Equal("Latte", Assert.Single(history.Items[1].Items).Name);
    }

    [Theory]
    [InlineData("arrived")]
    [InlineData("seated")]
    [InlineData("cancelled")]
    [InlineData("noShow")]
    [InlineData("expired")]
    [InlineData("rejected")]
    [InlineData("completed")]
    [InlineData("deadline")]
    [InlineData("hold")]
    [InlineData("response")]
    public async Task LifecycleIsRecheckedAfterTheLockBeforeSaving(string state)
    {
        await using var f = new ReservationSelectionFixture();
        f.AtTableLock = async () =>
        {
            var row = await f.Db.Reservations.SingleAsync();
            switch (state)
            {
                case "arrived": row.ArrivedAt = DateTime.UtcNow; break;
                case "seated": row.SeatedAt = DateTime.UtcNow; break;
                case "cancelled": row.StatusId = StatusIds.Reservation(ReservationStatus.Cancelled); break;
                case "noShow": row.StatusId = StatusIds.Reservation(ReservationStatus.NoShow); break;
                case "expired": row.StatusId = StatusIds.Reservation(ReservationStatus.Expired); break;
                case "rejected": row.StatusId = StatusIds.Reservation(ReservationStatus.Rejected); break;
                case "completed": row.StatusId = StatusIds.Reservation(ReservationStatus.Completed); break;
                case "deadline": row.NoShowDeadlineAt = DateTime.UtcNow.AddSeconds(-1); break;
                case "hold": row.StatusId = StatusIds.Reservation(ReservationStatus.PendingPayment); row.HoldExpiresAt = DateTime.UtcNow.AddSeconds(-1); break;
                case "response": row.StatusId = StatusIds.Reservation(ReservationStatus.AwaitingPaymentInstruction); row.RestaurantResponseExpiresAt = DateTime.UtcNow.AddSeconds(-1); break;
            }
            await f.Db.SaveChangesAsync();
        };
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(100, Request(1, 2), default));
        Assert.Equal(ErrorCode.PreselectionReadOnly, error.Code);
        Assert.Equal(1, await f.Db.ReservationSelectionRevisions.CountAsync());
        Assert.Equal("readOnly", (await f.Service.GetAsync(100, null, default)).Mode);
    }

    [Fact]
    public async Task OtherCustomersCannotReadHistoryRequestsOrSave()
    {
        await using var f = new ReservationSelectionFixture();
        f.SignIn(3, 5);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetAsync(100, null, default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.HistoryAsync(100, null, 1, 20, default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetRequestAsync(100, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.SaveAsync(100, Request(1, 2), default));
    }

    [Fact]
    public async Task RestaurantCanReadItsSelectionButCannotWriteOrCrossTenants()
    {
        await using var f = new ReservationSelectionFixture();
        f.SignIn(2, 3);
        var read = await f.Service.GetAsync(100, 1, default);
        Assert.Equal("readOnly", read.Mode);
        Assert.Equal("Az sekerli", Assert.Single(read.Items).Note);
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.SaveAsync(100, Request(1, 2), default));
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(100, 2, default));
        (await f.Db.UserRestaurants.SingleAsync()).IsActive = false;
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.HistoryAsync(100, 1, 1, 20, default));
    }

    [Theory]
    [InlineData("account")]
    [InlineData("version")]
    [InlineData("session")]
    public async Task RevokedAuthDoesNotReturnSelectionNotes(string kind)
    {
        await using var f = new ReservationSelectionFixture();
        switch (kind)
        {
            case "account": (await f.Db.Users.SingleAsync(row => row.Id == 1)).IsActive = false; break;
            case "version": (await f.Db.Users.SingleAsync(row => row.Id == 1)).SessionVersion++; break;
            case "session": (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == 1)).RevokedAt = DateTime.UtcNow; break;
        }
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(100, null, default));
    }

    [Fact]
    public async Task EmptyAggregateAndHistoryPaginationAreExplicit()
    {
        await using var f = new ReservationSelectionFixture();
        f.Db.Reservations.Add(new Reservation { Id = 101, CustomerUserId = 1, RestaurantId = 1, TableId = 1 });
        await f.Db.SaveChangesAsync();
        var read = await f.Service.GetAsync(101, null, default);
        Assert.Equal(0, read.Revision);
        Assert.Equal("readOnly", read.Mode);
        Assert.Empty(read.Items);
        await f.Service.SaveAsync(100, Request(1, 2), default);
        var page = await f.Service.HistoryAsync(100, null, 2, 1, default);
        Assert.Equal(1, Assert.Single(page.Items).Revision);
        Assert.Equal(2, page.TotalCount);
        await Assert.ThrowsAsync<BadRequestException>(() => f.Service.HistoryAsync(100, null, int.MaxValue, 100, default));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void QuantitiesMustBePositiveWholeIntegers(int quantity)
        => Assert.Throws<BadRequestException>(() => ReservationSelectionRequestPolicy.Normalize([new(10, quantity)]));

    [Fact]
    public void NotesDuplicatesAndStrictJsonHaveOneCanonicalValidation()
    {
        var normalized = ReservationSelectionRequestPolicy.Normalize([new(20, 1, "  "), new(10, 1, " note ")]);
        Assert.Equal("note", normalized[0].Note);
        Assert.Null(normalized[1].Note);
        Assert.Throws<BadRequestException>(() => ReservationSelectionRequestPolicy.Normalize([new(10, 1), new(10, 2)]));
        Assert.Throws<BadRequestException>(() => ReservationSelectionRequestPolicy.Normalize([new(10, 1, new string('x', 501))]));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveReservationSelectionRequest>("{\"RequestId\":\"00000000-0000-0000-0000-000000000001\",\"ExpectedRevision\":1,\"Items\":[],\"Bypass\":true}"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveReservationSelectionRequest>("{\"Items\":[]}"));
    }

    [Fact]
    public void CreationFingerprintIgnoresEquivalentMoneyScaleOffsetAndLineOrder()
    {
        var at = DateTimeOffset.UtcNow;
        var first = new CreateReservationRequest { TableId = 1, PeopleCount = 2, ReservedAt = at,
            ExpectedDepositAmount = 12.50m, Note = " note ", PreselectionItems = [new(20, 1), new(10, 2, " text ")] };
        var second = new CreateReservationRequest { TableId = 1, PeopleCount = 2, ReservedAt = at.ToOffset(TimeSpan.FromHours(4)),
            ExpectedDepositAmount = 12.5m, Note = "note", PreselectionItems = [new(10, 2, "text"), new(20, 1)] };
        Assert.Equal(ReservationSelectionRequestPolicy.CreationFingerprint(first), ReservationSelectionRequestPolicy.CreationFingerprint(second));
        second.AcceptsLimitedSeating = true;
        Assert.NotEqual(ReservationSelectionRequestPolicy.CreationFingerprint(first), ReservationSelectionRequestPolicy.CreationFingerprint(second));
    }

    [Fact]
    public async Task HistoryRowsAndTheirLinesCannotBeMutated()
    {
        await using var f = new ReservationSelectionFixture();
        (await f.Db.ReservationSelectionLines.SingleAsync()).Quantity = 500;
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Db.SaveChangesAsync());
    }

    [Fact]
    public void ReadyFlowStillRequiresTheRestaurantSettingAndRestaurantControllerHasNoMutations()
    {
        Assert.True(ReservationPreselectionPolicy.Ready);
        Assert.True(ReservationPreselectionPolicy.ExistingSelectionSupported);
        ReservationPreselectionPolicy.EnsureCanCreateSelection(true);
        Assert.Equal(ErrorCode.PreselectionDisabled, Assert.Throws<BusinessRuleException>(() => ReservationPreselectionPolicy.EnsureCanCreateSelection(false)).Code);
        Assert.Empty(typeof(RestaurantSelectionController).GetMethods().SelectMany(method => method.GetCustomAttributes(typeof(HttpPutAttribute), true)));
        Assert.Equal("5", Assert.Single(typeof(ReservationSelectionController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>()).Roles);
    }

    [Fact]
    public async Task EnabledReadyFlowAllowsEditsButAContractEndingOnlyStopsWrites()
    {
        await using var f = new ReservationSelectionFixture();
        (await f.Db.Restaurants.SingleAsync()).ReservationPreselectionEnabled = true;
        await f.Db.SaveChangesAsync();
        Assert.Equal("edit", (await f.Service.GetAsync(100, null, default)).Mode);
        Assert.True((await f.Service.GetAsync(100, null, default)).CanCreateSelection);
        Assert.Equal(2, (await f.Service.SaveAsync(100, Request(1, 4), default)).AppliedRevision);
        (await f.Db.RestaurantContracts.SingleAsync()).EndDate = DateTime.UtcNow.AddDays(-1);
        await f.Db.SaveChangesAsync();
        Assert.Equal("readOnly", (await f.Service.GetAsync(100, null, default)).Mode);
        Assert.Equal(2, (await f.Service.HistoryAsync(100, null, 1, 20, default)).TotalCount);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.SaveAsync(100, Request(2, 2), default));
        Assert.Equal(ErrorCode.PreselectionReadOnly, error.Code);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    public async Task OnlyAnActualSelectedManagerOrOwnerWithCurrentPermissionCanRead(int globalRole, int selectedRole)
    {
        await using var f = new ReservationSelectionFixture();
        (await f.Db.Users.SingleAsync(row => row.Id == 2)).RoleId = globalRole;
        (await f.Db.UserRestaurants.SingleAsync()).RoleId = selectedRole;
        if (selectedRole == 2) f.Db.RolePermissions.Add(new RolePermission { RoleId = 2, PermissionId = (int)PermissionCode.ManageReservations });
        await f.Db.SaveChangesAsync();
        f.SignIn(2, globalRole);
        f.Http.Request.Headers[ECafe.Shared.Http.RequestHeaderNames.ActiveRoleId] = selectedRole.ToString();
        Assert.Equal("readOnly", (await f.Service.GetAsync(100, 1, default)).Mode);
        f.Db.RolePermissions.RemoveRange(f.Db.RolePermissions.Where(row => row.RoleId == selectedRole));
        await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.GetAsync(100, 1, default));
    }

    [Fact]
    public async Task CreationLookupAndReplayAreBoundToTheWholeOwnReservationIntent()
    {
        await using var f = new ReservationSelectionFixture();
        var request = new CreateReservationRequest { TableId = 1, PeopleCount = 2, ReservedAt = DateTimeOffset.UtcNow.AddHours(1),
            PreselectionRequestId = Guid.NewGuid(), PreselectionItems = [new(10, 3, "Az sekerli")] };
        var reservation = await f.Db.Reservations.SingleAsync();
        reservation.PreselectionRequestId = request.PreselectionRequestId;
        reservation.PreselectionRequestHash = ReservationSelectionRequestPolicy.CreationFingerprint(request);
        await f.Db.SaveChangesAsync();
        var replay = await f.Service.FindCreationAsync(1, request, default);
        Assert.Equal(100, replay!.Id);
        Assert.NotNull(replay.CustomerUser);
        Assert.NotNull(replay.Table);
        Assert.NotNull(replay.Restaurant);
        Assert.Single(replay.SelectionRevisions);
        Assert.Equal(100, (await f.Service.GetCreationAsync(1, request.PreselectionRequestId.Value, default)).ReservationId);
        request.PeopleCount++;
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.FindCreationAsync(1, request, default));
        Assert.Equal(ErrorCode.PreselectionRequestConflict, error.Code);
        f.SignIn(3, 5);
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetCreationAsync(1, request.PreselectionRequestId.Value, default));
    }

    [Fact]
    public async Task ARevokedSessionWhileWaitingCannotAppendAndUnknownRequestIsNotSuccess()
    {
        await using var f = new ReservationSelectionFixture();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.GetRequestAsync(100, Guid.NewGuid(), default));
        f.AtTableLock = async () =>
        {
            (await f.Db.UserRefreshTokens.SingleAsync(row => row.UserId == 1)).RevokedAt = DateTime.UtcNow;
            await f.Db.SaveChangesAsync();
        };
        await Assert.ThrowsAsync<ForbiddenException>(() => f.Service.SaveAsync(100, Request(1, 2), default));
        Assert.Equal(1, await f.Db.ReservationSelectionRevisions.CountAsync());
    }

    [Fact]
    public async Task SelectionWriteLocksCustomerBeforeRestaurant()
    {
        await using var f = new ReservationSelectionFixture();
        await f.Service.SaveAsync(100, Request(1, 2), default);
        Assert.Equal(new[] { "user", "restaurant", "table" }, f.LockOrder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreationIdentityCannotLoseItsBindingWhenProductsAreRemoved(bool empty)
    {
        await using var f = new ReservationSelectionFixture();
        var request = new CreateReservationRequest { TableId = 1, PeopleCount = 2,
            ReservedAt = DateTimeOffset.UtcNow.AddHours(1), PreselectionRequestId = Guid.NewGuid(),
            PreselectionItems = [new(10, 3, "Az sekerli")] };
        var reservation = await f.Db.Reservations.SingleAsync();
        reservation.PreselectionRequestId = request.PreselectionRequestId;
        reservation.PreselectionRequestHash = ReservationSelectionRequestPolicy.CreationFingerprint(request);
        await f.Db.SaveChangesAsync();
        request.PreselectionItems = empty ? [] : null;

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => f.Service.FindCreationAsync(1, request, default));
        Assert.Equal(ErrorCode.PreselectionRequestConflict, error.Code);
        Assert.Single(await f.Db.Reservations.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryCreationWithoutSelectionIdentityKeepsNullAndEmptyCompatibility(bool empty)
    {
        await using var f = new ReservationSelectionFixture();
        Assert.Null(await f.Service.FindCreationAsync(1, new CreateReservationRequest
            { PreselectionItems = empty ? [] : null }, default));
    }

    /// <summary>Her niyyet ucun yeni UUID verir; repeat testleri eyni request obyektini tekrar istifade edir.</summary>
    private static SaveReservationSelectionRequest Request(long revision, int quantity)
        => new(Guid.NewGuid(), revision, [new(10, quantity, "Az sekerli")]);
}
