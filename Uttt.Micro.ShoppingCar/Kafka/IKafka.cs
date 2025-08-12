namespace Uttt.Micro.ShoppingCart.Kafka
{
    public interface IKafka
    {
        Task SendMessage(object message);
    }
}
