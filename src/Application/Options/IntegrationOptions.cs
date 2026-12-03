namespace SystemCorteReconex.Application.Options;

public sealed class SoapInstitutionalOptions
{
    public const string SectionName = "SoapInstitutional";

    public string EndpointUrl { get; set; } = "http://181.115.147.222/wsqrtest/wsbs.asmx";
    public int TimeoutSeconds { get; set; } = 60;
    public int JustInTimeTimeoutSeconds { get; set; } = 8;
    public int MaxReceivedMessageSizeBytes { get; set; } = 52_428_800; // 50 MB para ~17,000 puntos
    public int MaxRetries { get; set; } = 1;
    public int CircuitBreakerFailureThreshold { get; set; } = 3;
    public int CircuitBreakerOpenSeconds { get; set; } = 30;
    public int PeriodoPorDefecto { get; set; }
    public int RutaGlobalParametro { get; set; }

    /// <summary>
    /// Único WebMethod confirmado para la ingesta de puntos.
    /// </summary>
    public string IngestaCortesWebMethod { get; set; } = "W2Corte_ReporteParaCortesSIG";

    /// <summary>
    /// Marca configurable para enlazar/cambiar al WebMethod SOAP definitivo de validación Just-In-Time de pagos
    /// (QR simple, efectivo, tarjeta u otro medio).
    /// </summary>
    public string ValidacionPagoWebMethod { get; set; } = "PENDIENTE_WEBMETHOD_VALIDAR_PAGO";

    /// <summary>
    /// Marca configurable para enlazar/cambiar al WebMethod SOAP definitivo de consulta de reconexiones.
    /// </summary>
    public string ReconexionesWebMethod { get; set; } = "PENDIENTE_WEBMETHOD_RECONEXIONES";

    public SoapDataSetColumnsOptions Columnas { get; set; } = new();
}

public sealed class SoapDataSetColumnsOptions
{
    public string[] NumeroOrden { get; set; } = ["bscocNcoc", "liNcoc", "Ncoc", "liOrde", "Orde", "NumeroOrden", "NroOrden"];
    public string[] CodigoSocio { get; set; } = ["bscocNcnt", "liNcnt", "Ncnt", "CodigoSocio", "CodSocio", "Socio"];
    public string[] CodigoRuta { get; set; } = ["bscocNrut", "liNrut", "Nrut", "Ruta", "CodigoRuta"];
    public string[] Periodo { get; set; } = ["bscocCper", "liCper", "Cper", "Periodo"];
    public string[] Medidor { get; set; } = ["bsmedNume", "bsmednser", "Nmed", "Medidor", "NumeroMedidor", "CodMedidor"];
    public string[] ClienteNombre { get; set; } = ["dNomb", "Nombre", "Cliente", "NomSocio", "RazonSocial", "NombreCompleto"];
    public string[] Direccion { get; set; } = ["dLotes", "Direccion", "Dir", "Domicilio", "Ubicacion"];
    public string[] Deuda { get; set; } = ["bscocImor", "Deuda", "Importe", "Monto", "TotalDeuda", "Saldo"];
    public string[] Latitud { get; set; } = ["bscntlati", "Latitud", "Lat", "CoordY", "Y", "GpsLat"];
    public string[] Longitud { get; set; } = ["bscntlogi", "Longitud", "Lon", "Lng", "CoordX", "X", "GpsLon"];
}

public sealed class ItineroOptions
{
    public const string SectionName = "Itinero";

    public string OsmPbfPath { get; set; } = "mapas/bolivia-latest.osm.pbf";
    public string RouterDbPath { get; set; } = "mapas/bolivia.routerdb";
    public string VehicleProfile { get; set; } = "car";
    public double SnapRadiusMeters { get; set; } = 150.0;
    public bool CompilarRouterDbSiNoExiste { get; set; } = true;
}

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "SystemCorteReconex.Api";
    public string Audience { get; set; } = "SystemCorteReconex.Clients";
    public string SigningKey { get; set; } = string.Empty;
    public int ExpirationMinutes { get; set; } = 480;
}

public sealed class SyncWorkersOptions
{
    public const string SectionName = "SyncWorkers";

    public bool Habilitado { get; set; } = false;
    public int IngestaCortesIntervalMinutes { get; set; } = 60;
    public int DeltaQrIntervalSeconds { get; set; } = 180;
    public int ReconexionesIntervalSeconds { get; set; } = 120;
}

public sealed class DemoSimulationOptions
{
    public const string SectionName = "DemoSimulation";

    public bool Habilitado { get; set; } = true;
    public int PeriodoDemo { get; set; } = 888_888;
}
