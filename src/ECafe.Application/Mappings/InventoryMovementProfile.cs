using AutoMapper;
using ECafe.Application.DTOs.InventoryMovement;
using ECafe.Domain.Enums;

namespace ECafe.Application.Mappings
{
    public class InventoryMovementProfile : Profile
    {

        public InventoryMovementProfile()
        {
            CreateMap<CreateInventoryMovementRequest, Domain.Entities.InventoryMovement>()
                .ForMember(dest => dest.QuantityChange, opt => opt.Ignore())
                .ForMember(dest => dest.CostAmount, opt => opt.Ignore())
                .ForMember(dest => dest.UnitId, opt => opt.MapFrom(src => src.UnitId))
                .ForMember(dest => dest.MovementTypeId, opt => opt.MapFrom(src => src.MovementTypeId))
                .ForMember(dest => dest.Reason, opt => opt.MapFrom(src => string.IsNullOrWhiteSpace(src.Reason) ? null : src.Reason.Trim()))
                .ForMember(dest => dest.RestaurantId, opt => opt.Ignore())
                .ForMember(dest => dest.InventoryItemId, opt => opt.Ignore())
                .ForMember(dest => dest.RelatedOrderId, opt => opt.Ignore())
                .ForMember(dest => dest.InventoryItem, opt => opt.Ignore())
                .ForMember(dest => dest.Unit, opt => opt.Ignore())
                .ForMember(dest => dest.MovementType, opt => opt.Ignore());

            CreateMap<Domain.Entities.InventoryMovement, InventoryMovementResponse>()
                .ForMember(dest => dest.Id, opt => opt.MapFrom(src => src.Id))
                .ForMember(dest => dest.RestaurantId, opt => opt.MapFrom(src => src.RestaurantId))
                .ForMember(dest => dest.InventoryItemId, opt => opt.MapFrom(src => src.InventoryItemId))
                .ForMember(dest => dest.QuantityChange, opt => opt.MapFrom(src => src.QuantityChange))
                .ForMember(dest => dest.UnitId, opt => opt.MapFrom(src => src.UnitId))
                .ForMember(dest => dest.UnitName, opt => opt.MapFrom(src => src.Unit.Name))
                .ForMember(dest => dest.MovementTypeId, opt => opt.MapFrom(src => src.MovementTypeId))
                .ForMember(dest => dest.MovementType, opt => opt.MapFrom(src => src.MovementType.Name))
                .ForMember(dest => dest.MovementTypeCode, opt => opt.MapFrom(src => src.MovementType.Code))
                .ForMember(dest => dest.Reason, opt => opt.MapFrom(src => src.Reason))
                .ForMember(dest => dest.CreatedAt, opt => opt.MapFrom(src => src.CreatedAt));


            var canViewPurchaseCosts = false;
            CreateMap<Domain.Entities.InventoryMovement, InventoryMovementHistoryResponse>()
                .ForMember(dest => dest.Id, opt => opt.MapFrom(src => src.Id))
                .ForMember(dest => dest.RestaurantId, opt => opt.MapFrom(src => src.RestaurantId))
                .ForMember(dest => dest.InventoryItemId, opt => opt.MapFrom(src => src.InventoryItemId))
                .ForMember(dest => dest.QuantityChange, opt => opt.MapFrom(src => src.QuantityChange))
                .ForMember(dest => dest.UnitId, opt => opt.MapFrom(src => src.UnitId))
                .ForMember(dest => dest.UnitName, opt => opt.MapFrom(src => src.Unit.Name))
                .ForMember(dest => dest.UnitCode, opt => opt.MapFrom(src => src.Unit.Code))
                .ForMember(dest => dest.PurchaseCostAmount, opt => opt.MapFrom(src =>
                    canViewPurchaseCosts && src.MovementTypeId == (int)InventoryMovementTypeCode.Purchase && src.QuantityChange > 0
                        ? src.CostAmount : null))
                .ForMember(dest => dest.MovementTypeId, opt => opt.MapFrom(src => src.MovementTypeId))
                .ForMember(dest => dest.MovementType, opt => opt.MapFrom(src => src.MovementType.Name))
                .ForMember(dest => dest.MovementTypeCode, opt => opt.MapFrom(src => src.MovementType.Code))
                .ForMember(dest => dest.TimeZone, opt => opt.MapFrom(src => src.InventoryItem.Restaurant.TimeZone))
                .ForMember(dest => dest.OrderItemName, opt => opt.MapFrom(src =>
                    src.RelatedOrderItem != null && src.RelatedOrderItem.OrderId == src.RelatedOrderId &&
                    src.RelatedOrderItem.Order.RestaurantId == src.RestaurantId
                        ? src.RelatedOrderItem.NameSnapshot : null))
                .ForMember(dest => dest.OrderItemQuantity, opt => opt.MapFrom(src =>
                    src.RelatedOrderItem != null && src.RelatedOrderItem.OrderId == src.RelatedOrderId &&
                    src.RelatedOrderItem.Order.RestaurantId == src.RestaurantId
                        ? (int?)(src.MovementTypeId == (int)InventoryMovementTypeCode.OrderConsumption
                            ? src.RelatedOrderItem.ConsumedQuantitySnapshot ?? src.RelatedOrderItem.Quantity
                            : src.RelatedOrderItem.Quantity) : null))
                .ForMember(dest => dest.TableNo, opt => opt.MapFrom(src =>
                    src.RelatedOrderItem != null && src.RelatedOrderItem.OrderId == src.RelatedOrderId &&
                    src.RelatedOrderItem.Order.RestaurantId == src.RestaurantId &&
                    src.RelatedOrderItem.Order.Table.RestaurantId == src.RestaurantId
                        ? (int?)src.RelatedOrderItem.Order.Table.TableNo : null))
                .ForMember(dest => dest.Reason, opt => opt.MapFrom(src => src.Reason))
                .ForMember(dest => dest.CreatedAt, opt => opt.MapFrom(src => src.CreatedAt));

        }   
    }
}
