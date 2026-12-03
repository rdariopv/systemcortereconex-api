using System.ServiceModel;
using System.Xml;
using System.Xml.Serialization;

namespace SystemCorteReconex.Infrastructure.SoapClient;

/// <summary>
/// Contrato WCF (System.ServiceModel) para el Web Service SOAP institucional wsBS.
/// Solo se expone el WebMethod confirmado W2Corte_ReporteParaCortesSIG para la ingesta de puntos;
/// los demás WebMethods (validación QR y reconexiones) quedan preparados mediante marcas de endpoint.
/// </summary>
[ServiceContract(Namespace = "http://activebs.net/")]
public interface IWsBsSoapChannel : IClientChannel
{
    [OperationContract(Action = "http://activebs.net/W2Corte_ReporteParaCortesSIG", ReplyAction = "*")]
    [XmlSerializerFormat(SupportFaults = true)]
    Task<W2CorteReporteParaCortesSigResponse> W2Corte_ReporteParaCortesSIGAsync(W2CorteReporteParaCortesSigRequest request);

    // TODO: Agregar aquí [OperationContract] del WebMethod SOAP definitivo para validación Just-In-Time de pagos QR.
    // TODO: Agregar aquí [OperationContract] del WebMethod SOAP definitivo para consulta de reconexiones.
}

[MessageContract(WrapperName = "W2Corte_ReporteParaCortesSIG", WrapperNamespace = "http://activebs.net/", IsWrapped = true)]
public sealed class W2CorteReporteParaCortesSigRequest
{
    [MessageBodyMember(Namespace = "http://activebs.net/", Order = 0)]
    public int liNrut { get; set; }

    [MessageBodyMember(Namespace = "http://activebs.net/", Order = 1)]
    public int liNcnt { get; set; }

    [MessageBodyMember(Namespace = "http://activebs.net/", Order = 2)]
    public int liCper { get; set; }
}

[MessageContract(WrapperName = "W2Corte_ReporteParaCortesSIGResponse", WrapperNamespace = "http://activebs.net/", IsWrapped = true)]
public sealed class W2CorteReporteParaCortesSigResponse
{
    [MessageBodyMember(Namespace = "http://activebs.net/", Order = 0)]
    [XmlAnyElement]
    public XmlElement? W2Corte_ReporteParaCortesSIGResult { get; set; }
}
