namespace ShopCart.SharedKernel;

/// <summary>Fábrica de resultados: evita miembros estáticos en el tipo genérico y deja inferir el tipo.</summary>
public static class Result
{
    public static Result<T> Success<T>(T value) => new(value, null);

    public static Result<T> Failure<T>(DomainError error) => new(default, error);
}

/// <summary>Resultado de una operación que puede fallar de forma esperable, sin recurrir a excepciones.</summary>
public readonly record struct Result<T>
{
    private readonly T? _value;
    private readonly DomainError? _error;

    internal Result(T? value, DomainError? error)
    {
        _value = value;
        _error = error;
    }

    public bool IsSuccess => _error is null;

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");

    public DomainError Error => _error
        ?? throw new InvalidOperationException("A successful result has no error.");
}
