using Newtonsoft.Json;
using Uttt.Micro.ShoppingCart.Contract;
using Uttt.Micro.ShoppingCart.Models.Dto;

namespace Uttt.Micro.ShoppingCart.Services
{
    public class ProductoServices : IProductoService
    {
        private readonly IHttpClientFactory _httpClientFactory;

        public ProductoServices(IHttpClientFactory httpClientFactory)
        {
            _httpClientFactory = httpClientFactory;
        }

        public async Task<IEnumerable<ProductDto>> GetProductos()
        {
            var client = _httpClientFactory.CreateClient("Product");
            var response = await client.GetAsync("/api/Product");
            var apiContent = await response.Content.ReadAsStringAsync();
            var resp = JsonConvert.DeserializeObject<ResponseDto>(apiContent);
            if (resp.IsSuccess)
            {
                return JsonConvert.DeserializeObject<IEnumerable<ProductDto>>(Convert.ToString(resp.Result));
            }
            return new List<ProductDto>();
        }
    }
}
