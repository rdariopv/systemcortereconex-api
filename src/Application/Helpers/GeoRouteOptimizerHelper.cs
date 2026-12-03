using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Application.Helpers;

/// <summary>
/// Ordena paradas mediante Vecino Más Cercano + 2-Opt para obtener la ruta más corta
/// antes de trazar la geometría sobre calles con Itinero.
/// </summary>
public static class GeoRouteOptimizerHelper
{
    public static double DistanciaMetros(Coordenada a, Coordenada b)
    {
        const double R = 6_371_000.0;
        var dLat = (b.Latitud - a.Latitud) * Math.PI / 180.0;
        var dLon = (b.Longitud - a.Longitud) * Math.PI / 180.0;
        var lat1 = a.Latitud * Math.PI / 180.0;
        var lat2 = b.Latitud * Math.PI / 180.0;
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(h), Math.Sqrt(1 - h));
    }

    public static List<T> OptimizarRutaMasCorta<T>(
        Coordenada inicio,
        IReadOnlyList<T> items,
        Func<T, Coordenada> selector)
    {
        if (items.Count <= 1)
        {
            return items.ToList();
        }

        // 1. Nearest Neighbor desde punto de inicio
        var restantes = items.ToList();
        var ordenadas = new List<T>(items.Count);
        var actual = inicio;

        while (restantes.Count > 0)
        {
            var bestIdx = 0;
            var bestDist = double.MaxValue;
            for (var i = 0; i < restantes.Count; i++)
            {
                var d = DistanciaMetros(actual, selector(restantes[i]));
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }

            var elegido = restantes[bestIdx];
            ordenadas.Add(elegido);
            actual = selector(elegido);
            restantes.RemoveAt(bestIdx);
        }

        // 2. Mejora local 2-Opt manteniendo fijo el origen inicial
        var mejorado = true;
        var iter = 0;
        while (mejorado && iter < 25 && ordenadas.Count >= 4)
        {
            mejorado = false;
            iter++;
            for (var i = 0; i < ordenadas.Count - 2; i++)
            {
                var prevA = i == 0 ? inicio : selector(ordenadas[i - 1]);
                var a = selector(ordenadas[i]);
                for (var j = i + 2; j < ordenadas.Count; j++)
                {
                    var b = selector(ordenadas[j - 1]);
                    var nextB = selector(ordenadas[j]);
                    var distActual = DistanciaMetros(prevA, a) + DistanciaMetros(b, nextB);
                    var distNueva = DistanciaMetros(prevA, b) + DistanciaMetros(a, nextB);

                    if (distNueva + 1.0 < distActual)
                    {
                        ordenadas.Reverse(i, j - i);
                        mejorado = true;
                        a = selector(ordenadas[i]);
                    }
                }
            }
        }

        return ordenadas;
    }
}
