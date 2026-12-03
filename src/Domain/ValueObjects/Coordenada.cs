namespace SystemCorteReconex.Domain.ValueObjects;

/// <summary>
/// Coordenada geográfica WGS 84 (SRID 4326).
/// </summary>
public readonly record struct Coordenada(double Latitud, double Longitud)
{
    public bool EsGeograficamenteValida() =>
        !double.IsNaN(Latitud) &&
        !double.IsNaN(Longitud) &&
        Latitud is >= -90.0 and <= 90.0 &&
        Longitud is >= -180.0 and <= 180.0 &&
        (Math.Abs(Latitud) > 0.0001 || Math.Abs(Longitud) > 0.0001);

    /// <summary>
    /// Valida que la coordenada caiga dentro del bounding box aproximado de Bolivia.
    /// </summary>
    public bool EstaEnBolivia() =>
        EsGeograficamenteValida() &&
        Latitud is >= -23.5 and <= -9.5 &&
        Longitud is >= -70.0 and <= -57.0;
}
