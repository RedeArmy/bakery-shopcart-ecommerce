namespace ShopCart.WebKernel;

/// <summary>El servicio no puede atender ahora la petición, pero podrá en un momento: se responde 503 con <c>Retry-After</c>.</summary>
public sealed class ServiceBusyException : Exception
{
    public ServiceBusyException()
    {
    }

    public ServiceBusyException(string message)
        : base(message)
    {
    }

    public ServiceBusyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
