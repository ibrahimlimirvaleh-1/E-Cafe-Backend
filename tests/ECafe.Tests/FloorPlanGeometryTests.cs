using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.FloorPlans;
using ECafe.Application.Services.FloorPlans;
using ECafe.Domain.Exceptions;
using Xunit;

namespace ECafe.Tests;

public sealed class FloorPlanGeometryTests
{
    [Fact]
    public void FloorPlanAcceptsEdgesAndSortsStableTableIds()
    {
        FloorPlanPoint[] input = [new(2, 1, 1), new(1, 0, 0.123456m)];
        Assert.Equal(input.Reverse(), FloorPlanGeometry.Validate(input));
    }

    [Fact]
    public void FloorPlanRejectsMalformedDuplicateAndOversizedMarkerSets()
    {
        FloorPlanPoint[][] invalid = [
            [new(0, 0, 0)], [new(1, -0.01m, 0.5m)], [new(1, 0, 1.01m)],
            [new(1, 0.1234567m, 0)], [new(1, 0, 0), new(1, 1, 1)], [null!],
            Enumerable.Range(1, FloorPlanGeometry.MaxPoints + 1).Select(id => new FloorPlanPoint(id, 0, 0)).ToArray()
        ];
        Assert.All(invalid, points =>
            Assert.Equal(ErrorCode.FloorPlanInvalid, Assert.Throws<BadRequestException>(() => FloorPlanGeometry.Validate(points)).Code));
        Assert.Empty(FloorPlanGeometry.Validate([]));
    }
}
