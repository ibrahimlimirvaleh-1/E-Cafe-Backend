using ECafe.Application.DTOs.RestaurantContract;

namespace ECafe.Application.Services.RestaurantContract.Abstract
{
    public interface IContractDocumentGenerator
    {
        GeneratedContractDocument Generate(RestaurantContractDocumentData data);
        byte[] CreateOwnerApprovedCopy(byte[] original, string contractNumber, DateTime approvedAtUtc);
        byte[] PrepareOfficialRead(byte[] original, string contractNumber, DateTime? approvedAtUtc);
    }
}
