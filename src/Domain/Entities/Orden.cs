using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Domain.Entities;

public sealed class Orden
{
    public long OrdenId { get; set; }
    public TipoOrden TipoOrden { get; set; }
    public int NumeroOrdenWs { get; set; }
    public int CodigoSocio { get; set; }
    public int CodigoRuta { get; set; }
    public int Periodo { get; set; }
    public string? Medidor { get; set; }
    public string? ClienteNombre { get; set; }
    public string? Direccion { get; set; }
    public decimal DeudaReferencial { get; set; }
    public Coordenada UbicacionOriginal { get; set; }
    public Coordenada? UbicacionSnapped { get; set; }
    public int? ZonaId { get; set; }
    public int? PersonaAsignadaId { get; set; }
    public EstadoOrden Estado { get; set; } = EstadoOrden.Pendiente;
    public PrioridadOrden Prioridad { get; set; } = PrioridadOrden.Normal;
    public int? OrdenRutaSecuencia { get; set; }
    public int? LecturaEjecucion { get; set; }
    public string? ObservacionEjecucion { get; set; }
    public string? FotoRuta { get; set; }
    public DateTime? FechaEjecucion { get; set; }
    public Coordenada? UbicacionEjecucion { get; set; }
    public bool ValidadoOffline { get; set; }
    public DateTime FechaIngesta { get; set; } = DateTime.UtcNow;
    public DateTime FechaActualizacion { get; set; } = DateTime.UtcNow;
}

public sealed class AuditoriaQr
{
    public long AuditoriaId { get; set; }
    public long OrdenId { get; set; }
    public int CodigoSocio { get; set; }
    public TipoValidacionQr TipoValidacion { get; set; }
    public string WebMethodInvocado { get; set; } = string.Empty;
    public bool PagoDetectado { get; set; }
    public bool ValidadoOffline { get; set; }
    public string? DetalleRespuesta { get; set; }
    public Coordenada? UbicacionOperario { get; set; }
    public int? PersonaId { get; set; }
    public DateTime FechaConsulta { get; set; } = DateTime.UtcNow;
}

public sealed class Persona
{
    public int PersonaId { get; set; }
    public string CodigoEmpleado { get; set; } = string.Empty;
    public string Nombres { get; set; } = string.Empty;
    public string Apellidos { get; set; } = string.Empty;
    public string? Documento { get; set; }
    public string? Telefono { get; set; }
    public bool Activo { get; set; }
}

public sealed class UsuarioAuth
{
    public int UsuarioId { get; set; }
    public int PersonaId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string NombreCompleto { get; set; } = string.Empty;
    public bool Activo { get; set; }
    public IReadOnlyList<string> Roles { get; set; } = Array.Empty<string>();
}
