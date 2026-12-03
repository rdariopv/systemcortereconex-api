namespace SystemCorteReconex.Domain.Enums;

/// <summary>
/// Tipo de orden operativa en campo.
/// </summary>
public enum TipoOrden : byte
{
    Corte = 1,
    Reconexion = 2
}

/// <summary>
/// Estado del ciclo de vida de una orden de corte o reconexión.
/// </summary>
public enum EstadoOrden : byte
{
    Pendiente = 1,
    Asignada = 2,
    EnRuta = 3,
    Ejecutada = 4,
    CanceladoPorPago = 5,
    Observada = 6
}

/// <summary>
/// Prioridad operativa. Las reconexiones siempre tienen prioridad alta.
/// </summary>
public enum PrioridadOrden : byte
{
    Alta = 1,
    Normal = 2
}

/// <summary>
/// Origen de la verificación de pago QR contra el Web Service SOAP institucional.
/// </summary>
public enum TipoValidacionQr : byte
{
    JustInTime = 1,
    DeltaSyncBackground = 2,
    OfflineFallback = 3
}

/// <summary>
/// Nombres canónicos de roles RBAC del sistema.
/// </summary>
public static class RolesSistema
{
    public const string Admin = "Admin";
    public const string Supervisor = "Supervisor";
    public const string Cortador = "Cortador";
    public const string Reconectador = "Reconectador";
    public const string Hibrido = "Hibrido";
}
