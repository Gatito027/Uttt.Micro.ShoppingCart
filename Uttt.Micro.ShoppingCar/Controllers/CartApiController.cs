using AutoMapper;
using Azure;
using Confluent.Kafka;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json;
using System.Text.Json;
using Uttt.Micro.ShoppingCart.Contract;
using Uttt.Micro.ShoppingCart.Data;
using Uttt.Micro.ShoppingCart.Models;
using Uttt.Micro.ShoppingCart.Models.Dto;

namespace Uttt.Micro.ShoppingCart.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class CartApiController : ControllerBase
    {
        private ResponseDto _response;
        private IMapper _mapper;
        private readonly AppDbContext _db;
        private readonly IProductoService _productoService;
        private readonly ICouponService _couponService;
        //agregar Kafka
        private readonly IProducer<string, string> _kafkaProducer;
        private readonly IConfiguration _configuration;

        public CartApiController(AppDbContext db, IMapper mapper, IProductoService productoService, ICouponService couponService,
            IConfiguration configuration)
        {
            //inyectar Kafka (messageBus)
            var config = new ProducerConfig
            {
                BootstrapServers = "localhost:9094",
                SecurityProtocol = SecurityProtocol.Plaintext,

                // Recomendado para garantizar entrega única (puedes desactivarlo en pruebas rápidas)
                EnableIdempotence = true,
                Acks = Acks.All,
                MessageSendMaxRetries = 3,
                RetryBackoffMs = 100,

                // Opcional: mejora el rendimiento en producción
                LingerMs = 5,
                BatchSize = 32 * 1024, // 32 KB

                // Identificación útil para logs
                ClientId = "shoppingcar-producer"
            };
            //Console.WriteLine($"Kafka BootstrapServers: {config.BootstrapServers}");
            _kafkaProducer = new ProducerBuilder<string, string>(config).Build();
            _configuration = configuration;
            _db = db;
            this._response = new ResponseDto();
            _mapper = mapper;
            _productoService = productoService;
            _couponService = couponService;
        }
        [HttpPost("ApplyCoupon")]
        public async Task<object> ApplyCoupon([FromBody] CartDto cartDto)
        {
            try
            {
                var cartFromDb = await _db.CartHeaders.FirstAsync(u => u.UserId == cartDto.CartHeader.UserId);
                cartFromDb.CouponCode = cartDto.CartHeader.CouponCode;
                _db.CartHeaders.Update(cartFromDb);
                await _db.SaveChangesAsync();
                _response.Result = true;
            }
            catch (Exception ex)
            {
                _response.IsSuccess = false;
                _response.Message = ex.ToString();
            }
            return _response;
        }
        [HttpGet("GetCart/{userId}")]
        public async Task<ResponseDto> GetCart(string userId)
        {
            try
            {
                CartDto cart = new()
                {
                    CartHeader = _mapper.Map<CartHeaderDto>(_db.CartHeaders.First(u => u.UserId == userId))
                };
                
                cart.CartDetailsDtos = _mapper.Map<IEnumerable<CartDetailsDto>>(_db.CartDetails.Where(u => u.CartHeaderId == cart.CartHeader.CartHeaderId));
                //Console.WriteLine($"Items: {JsonConvert.SerializeObject(cart.CartDetailsDtos)}");
                IEnumerable<ProductDto> productDto = await _productoService.GetProductos();
                foreach (var item in cart.CartDetailsDtos)
                {
                    item.ProductDto = productDto.FirstOrDefault(p => p.ProductId == item.ProductId);
                    cart.CartHeader.CartTotal += (item.Count * item.ProductDto.Price);
                }
                if(!string.IsNullOrEmpty(cart.CartHeader.CouponCode))
                {
                    CouponDto coupon = await _couponService.GetCoupon(cart.CartHeader.CouponCode);
                    if(coupon != null && cart.CartHeader.CartTotal > coupon.MinAmount)
                    {
                        cart.CartHeader.CartTotal -= coupon.DiscountAmount;
                        cart.CartHeader.Discount = coupon.DiscountAmount;
                    }
                }
                _response.Result = cart;
            }
            catch (Exception ex)
            {
                _response.IsSuccess = false;
                _response.Message = ex.Message;
            }
            return _response;
        }
        [HttpPost("RemoveCoupon")]
        public async Task<object> RemoveCoupon([FromBody] CartDto cartDto)
        {
            try
            {
                var cartFromDb = await _db.CartHeaders.FirstAsync(u => u.UserId == cartDto.CartHeader.UserId);
                cartFromDb.CouponCode = "";
                _db.CartHeaders.Update(cartFromDb);
                await _db.SaveChangesAsync();
                _response.Result = true;
            }
            catch(Exception ex)
            {
                _response.IsSuccess=false;
                _response.Message = ex.ToString();
            }
            return _response;
        }
        [HttpPost("CartUpsert")]
        public async Task<ResponseDto> CartUpsert(CartDto cartDto)
        {
            try
            {
                Console.WriteLine("CartDto recibido:");
                Console.WriteLine($"UserId: {cartDto.CartHeader.UserId}");
                Console.WriteLine($"Items: {JsonConvert.SerializeObject(cartDto.CartDetailsDtos)}");

                // Buscar el CartHeader existente por UserId
                var cartHeaderFromDb = await _db.CartHeaders
                    .FirstOrDefaultAsync(u => u.UserId == cartDto.CartHeader.UserId);

                if (cartHeaderFromDb == null)
                {
                    // Si no existe, crear uno nuevo
                    var newCartHeader = _mapper.Map<CartHeader>(cartDto.CartHeader);
                    _db.CartHeaders.Add(newCartHeader);
                    await _db.SaveChangesAsync();

                    cartHeaderFromDb = newCartHeader; // Reutilizar el nuevo CartHeader
                }

                // Procesar el primer CartDetail (puedes adaptar esto para múltiples detalles)
                var incomingDetail = cartDto.CartDetailsDtos.First();
                incomingDetail.CartHeaderId = cartHeaderFromDb.CartHeaderId;

                var existingDetail = await _db.CartDetails
                    .FirstOrDefaultAsync(d => d.ProductId == incomingDetail.ProductId &&
                                              d.CartHeaderId == cartHeaderFromDb.CartHeaderId);

                if (existingDetail == null)
                {
                    // Si no existe el detalle, agregarlo
                    _db.CartDetails.Add(_mapper.Map<CartDetails>(incomingDetail));
                }
                else
                {
                    // Si ya existe, actualizar la cantidad
                    existingDetail.Count += incomingDetail.Count;
                    _db.CartDetails.Update(existingDetail);
                }

                await _db.SaveChangesAsync();
                _response.Result = cartDto;
            }
            catch (Exception ex)
            {
                _response.IsSuccess = false;
                _response.Message = ex.Message;
            }

            return _response;
        }

        [HttpPost("RemoveCart")]
        public async Task<ResponseDto> RemoveCart([FromBody] int cartDetailsId)
        {
            try
            {
                CartDetails cartDetails = _db.CartDetails.First(u => u.CartDetailsId == cartDetailsId);

                int totalCountOfCartItem = _db.CartDetails.Where(u => u.CartHeaderId == cartDetails.CartHeaderId).Count();
                _db.CartDetails.Remove(cartDetails);
                if (totalCountOfCartItem == 1)
                {
                    var cartHeaderToRemove = await _db.CartHeaders
                        .FirstOrDefaultAsync(u => u.CartHeaderId == cartDetails.CartHeaderId);
                    _db.CartHeaders.Remove(cartHeaderToRemove);
                }
                await _db.SaveChangesAsync();
                _response.Result = true;
            }
            catch (Exception ex)
            {
                _response.Message = ex.Message.ToString();
                _response.IsSuccess = false;
            }
            return _response;
        }
        /*[HttpPost("EmailCartRequest")]
        public async Task<object> EmailCartRequest([FromBody] CartDto cartDto)
        {
            try 
            {
                await _messageBus.SendMessage(cartDto, _configuration.GetValue<String>("TopicAndQueNames:EmailShoppingCartQueue"));
                _response.Result = true;
            }
            catch (Exception ex)
            {
                _response.IsSuccess=false;
                _response.Message = ex.ToString();
            }
            return _response;
        }*/

        [HttpPost("EmailCartRequest")]
        public async Task<object> EmailCartRequest([FromBody] CartDto cartDto)
        {
            try
            {
                var message = System.Text.Json.JsonSerializer.Serialize(cartDto);
                var topic = _configuration.GetValue<string>("TopicAndQueNames:EmailShoppingCartTopic");

                var deliveryResult = await _kafkaProducer.ProduceAsync(topic, new Message<string, string>
                {
                    Key = cartDto.CartHeader.CartHeaderId.ToString(), // ✅ Aquí se incluye el UserId como clave
                    Value = message
                });

                if (deliveryResult.Status == PersistenceStatus.Persisted)
                {
                    _response.Result = true;
                }
                else
                {
                    _response.IsSuccess = false;
                    _response.Message = "Kafka did not persist the message.";
                }
            }
            catch (ProduceException<string, string> ex)
            {
                _response.IsSuccess = false;
                _response.Message = $"Kafka produce error: {ex.Error.Reason}";
            }
            catch (Exception ex)
            {
                _response.IsSuccess = false;
                _response.Message = $"General error: {ex.Message}";
            }

            return _response;
        }
    }
    //Cundo se genere una order de compra simular enviado de correo
    //SendMessage() -- buscar algo con Kafka
    //nombre de la Queue
    
}
