using Uttt.Micro.ShoppingCart.Models.Dto;

namespace Uttt.Micro.ShoppingCart.Contract
{
    public interface IProductoService
    {
        Task<IEnumerable<ProductDto>> GetProductos();
    }
}
