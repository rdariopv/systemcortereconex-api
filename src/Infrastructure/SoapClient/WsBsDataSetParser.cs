using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Infrastructure.SoapClient;

/// <summary>
/// Parsea respuestas XML DataSet (diffgram/schema) devueltas por los WebMethods de wsBS.
/// </summary>
public static class WsBsDataSetParser
{
    private static readonly XNamespace DiffgramNs = "urn:schemas-microsoft-com:xml-diffgram-v1";
    private static readonly XNamespace XmlSchemaNs = "http://www.w3.org/2001/XMLSchema";

    public static IReadOnlyList<OrdenIngestaWsDto> ParseOrdenes(
        XmlElement? xmlResult,
        TipoOrden tipoOrden,
        SoapDataSetColumnsOptions cols)
    {
        var filas = ExtraerFilas(xmlResult);
        if (filas.Count == 0)
        {
            return Array.Empty<OrdenIngestaWsDto>();
        }

        var resultado = new List<OrdenIngestaWsDto>(filas.Count);
        foreach (var fila in filas)
        {
            var socio = ParseInt(BuscarValor(fila, cols.CodigoSocio));
            var nroOrden = ParseInt(BuscarValor(fila, cols.NumeroOrden));
            var ruta = ParseInt(BuscarValor(fila, cols.CodigoRuta));
            var periodo = ParseInt(BuscarValor(fila, cols.Periodo));
            var lat = ParseDouble(BuscarValor(fila, cols.Latitud));
            var lon = ParseDouble(BuscarValor(fila, cols.Longitud));
            var deuda = ParseDecimal(BuscarValor(fila, cols.Deuda));

            resultado.Add(new OrdenIngestaWsDto(
                tipoOrden,
                nroOrden > 0 ? nroOrden : socio,
                socio,
                ruta,
                periodo,
                BuscarValor(fila, cols.Medidor),
                BuscarValor(fila, cols.ClienteNombre),
                BuscarValor(fila, cols.Direccion),
                deuda,
                new Coordenada(lat, lon)));
        }

        return resultado;
    }

    public static (decimal DeudaTotal, bool TieneDeudaPendiente, string? RawXml) ParseDeuda(
        XmlElement? xmlResult,
        SoapDataSetColumnsOptions cols)
    {
        if (xmlResult is null)
        {
            return (0m, false, null);
        }

        var filas = ExtraerFilas(xmlResult);
        if (filas.Count == 0)
        {
            return (0m, false, xmlResult.OuterXml);
        }

        var totalDeuda = 0m;
        foreach (var fila in filas)
        {
            totalDeuda += ParseDecimal(BuscarValor(fila, cols.Deuda));
        }

        return (totalDeuda, totalDeuda > 0m, xmlResult.OuterXml);
    }

    public static IReadOnlyList<XElement> ExtraerFilas(XmlElement? xmlResult)
    {
        if (xmlResult is null)
        {
            return Array.Empty<XElement>();
        }

        var root = XElement.Parse(xmlResult.OuterXml);
        var diffgram = root.Descendants(DiffgramNs + "diffgram").FirstOrDefault() ?? root;

        var dataSetContainer = diffgram
            .Elements()
            .FirstOrDefault(e => e.Name.Namespace != XmlSchemaNs && e.HasElements);

        if (dataSetContainer is null)
        {
            return Array.Empty<XElement>();
        }

        // Si el contenedor ya representa la tabla (hijos directos son columnas simples), devolver ese nivel;
        // de lo contrario devolver las filas hijas del NewDataSet.
        var hijos = dataSetContainer.Elements().ToList();
        return hijos.Any(h => h.HasElements) ? hijos : [dataSetContainer];
    }

    private static string? BuscarValor(XElement fila, IReadOnlyCollection<string> nombresPosibles)
    {
        var diccionario = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in fila.Elements())
        {
            diccionario[el.Name.LocalName] = el.Value.Trim();
        }

        foreach (var candidato in nombresPosibles)
        {
            if (diccionario.TryGetValue(candidato, out var valor) && !string.IsNullOrWhiteSpace(valor))
            {
                return valor;
            }
        }

        return null;
    }

    private static int ParseInt(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static decimal ParseDecimal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0m;
        }

        var normalized = raw.Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    }

    private static double ParseDouble(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0d;
        }

        var normalized = raw.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0d;
    }
}
