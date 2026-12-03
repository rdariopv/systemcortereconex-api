using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SystemCorteReconex.Application.Helpers;

/// <summary>
/// Convierte polígonos GeoJSON (Feature o Polygon) a WKT para SQL Server GEOGRAPHY (SRID 4326).
/// </summary>
public static class GeoJsonWktConverter
{
    public static string PolygonGeoJsonToWkt(string geoJson)
    {
        if (string.IsNullOrWhiteSpace(geoJson))
        {
            throw new ArgumentException("El GeoJSON del polígono no puede estar vacío.", nameof(geoJson));
        }

        using var doc = JsonDocument.Parse(geoJson);
        var geometry = ExtraerGeometriaPolygon(doc.RootElement);

        if (!geometry.TryGetProperty("coordinates", out var rings) || rings.ValueKind != JsonValueKind.Array || rings.GetArrayLength() == 0)
        {
            throw new ArgumentException("El GeoJSON no contiene anillos de coordenadas válidos.");
        }

        var wktRings = new List<string>(rings.GetArrayLength());
        foreach (var ring in rings.EnumerateArray())
        {
            if (ring.ValueKind != JsonValueKind.Array || ring.GetArrayLength() < 3)
            {
                throw new ArgumentException("Cada anillo del polígono debe tener al menos 3 vértices.");
            }

            var coords = new List<(double Lon, double Lat)>(ring.GetArrayLength() + 1);
            foreach (var pt in ring.EnumerateArray())
            {
                if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2)
                {
                    throw new ArgumentException("Coordenada GeoJSON inválida.");
                }

                var lon = pt[0].GetDouble();
                var lat = pt[1].GetDouble();
                if (lat is < -90 or > 90 || lon is < -180 or > 180)
                {
                    throw new ArgumentException($"Coordenada fuera de rango WGS84: ({lat}, {lon}).");
                }

                coords.Add((lon, lat));
            }

            // Cerrar anillo si el primer y último vértice difieren
            var first = coords[0];
            var last = coords[^1];
            if (Math.Abs(first.Lon - last.Lon) > 1e-9 || Math.Abs(first.Lat - last.Lat) > 1e-9)
            {
                coords.Add(first);
            }

            if (coords.Count < 4)
            {
                throw new ArgumentException("Un anillo de polígono cerrado debe tener al menos 4 puntos.");
            }

            // SQL Server GEOGRAPHY requiere orientación antihoraria (CCW) para anillos exteriores
            if (wktRings.Count == 0 && CalcularAreaConSigno(coords) < 0)
            {
                coords.Reverse();
            }

            var sb = new StringBuilder("(");
            for (var i = 0; i < coords.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(coords[i].Lon.ToString("G17", CultureInfo.InvariantCulture));
                sb.Append(' ');
                sb.Append(coords[i].Lat.ToString("G17", CultureInfo.InvariantCulture));
            }
            sb.Append(')');
            wktRings.Add(sb.ToString());
        }

        return $"POLYGON ({string.Join(", ", wktRings)})";
    }

    private static JsonElement ExtraerGeometriaPolygon(JsonElement root)
    {
        if (!root.TryGetProperty("type", out var typeEl))
        {
            throw new ArgumentException("El GeoJSON debe incluir la propiedad 'type'.");
        }

        var type = typeEl.GetString();
        if (string.Equals(type, "Feature", StringComparison.OrdinalIgnoreCase))
        {
            if (!root.TryGetProperty("geometry", out var geom))
            {
                throw new ArgumentException("El Feature GeoJSON no contiene 'geometry'.");
            }
            return ExtraerGeometriaPolygon(geom);
        }

        if (string.Equals(type, "FeatureCollection", StringComparison.OrdinalIgnoreCase))
        {
            if (!root.TryGetProperty("features", out var features) || features.GetArrayLength() == 0)
            {
                throw new ArgumentException("El FeatureCollection GeoJSON está vacío.");
            }
            return ExtraerGeometriaPolygon(features[0]);
        }

        if (!string.Equals(type, "Polygon", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Solo se soportan geometrías tipo 'Polygon' (recibido: '{type}').");
        }

        return root;
    }

    private static double CalcularAreaConSigno(IReadOnlyList<(double Lon, double Lat)> ring)
    {
        double area = 0;
        for (var i = 0; i < ring.Count - 1; i++)
        {
            area += (ring[i].Lon * ring[i + 1].Lat) - (ring[i + 1].Lon * ring[i].Lat);
        }
        return area / 2.0;
    }
}
