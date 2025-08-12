using Uttt.Micro.ShoppingCart.Models.Dto;

namespace Uttt.Micro.ShoppingCart.Contract
{
    public interface ICouponService
    {
        Task<CouponDto> GetCoupon(string couponCode);
    }
}
