namespace ShopCart.Migrator;

/// <summary>Un cambio que la herramienta rechaza (deriva, fuera de orden, collation): es un problema de los scripts o de la base.</summary>
public sealed class MigrationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Una variable de entorno que falta o no vale.</summary>
public sealed class ConfigurationException(string message) : Exception(message);
