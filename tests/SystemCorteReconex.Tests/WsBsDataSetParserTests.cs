using System.Xml;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Infrastructure.SoapClient;

namespace SystemCorteReconex.Tests;

public sealed class WsBsDataSetParserTests
{
    [Fact]
    public void ParseOrdenes_W2CorteReporteParaCortesSIG_ColumnasRealesWsBs_ExtraeCamposYCoordenadas()
    {
        const string xml = """
            <W2Corte_ReporteParaCortesSIGResult xmlns="http://activebs.net/">
              <diffgr:diffgram xmlns:msdata="urn:schemas-microsoft-com:xml-msdata" xmlns:diffgr="urn:schemas-microsoft-com:xml-diffgram-v1">
                <NewDataSet xmlns="">
                  <Table diffgr:id="Table1">
                    <bscocNcoc>4798828</bscocNcoc>
                    <bscntCodf>1700025</bscntCodf>
                    <bscocNcnt>5658</bscocNcnt>
                    <dNomb>VILLARROEL RIVERO JUAN AQUINO</dNomb>
                    <bscocNmor>4</bscocNmor>
                    <bscocImor>455.48</bscocImor>
                    <bsmednser>331595              </bsmednser>
                    <bsmedNume>331595              </bsmedNume>
                    <bscntlati>-16.3837955000</bscntlati>
                    <bscntlogi>-60.9541891000</bscntlogi>
                    <dNcat>Domestica</dNcat>
                    <dCobc>SIN OBSERVACION CORTE</dCobc>
                    <dLotes>UV9 MZ:08 L:02</dLotes>
                  </Table>
                </NewDataSet>
              </diffgr:diffgram>
            </W2Corte_ReporteParaCortesSIGResult>
            """;

        var doc = new XmlDocument();
        doc.LoadXml(xml);

        var items = WsBsDataSetParser.ParseOrdenes(
            doc.DocumentElement,
            TipoOrden.Corte,
            new SoapDataSetColumnsOptions());

        var orden = Assert.Single(items);
        Assert.Equal(TipoOrden.Corte, orden.TipoOrden);
        Assert.Equal(4798828, orden.NumeroOrdenWs);
        Assert.Equal(5658, orden.CodigoSocio);
        Assert.Equal("331595", orden.Medidor);
        Assert.Equal("VILLARROEL RIVERO JUAN AQUINO", orden.ClienteNombre);
        Assert.Equal("UV9 MZ:08 L:02", orden.Direccion);
        Assert.Equal(455.48m, orden.DeudaReferencial);
        Assert.True(orden.Ubicacion.EstaEnBolivia());
    }

    [Fact]
    public void ParseDeuda_ObtenerDeudaSocioDS_SumaSaldoCorrectamente()
    {
        const string xml = """
            <ObtenerDeudaSocioDSResult xmlns="http://activebs.net/">
              <diffgr:diffgram xmlns:diffgr="urn:schemas-microsoft-com:xml-diffgram-v1">
                <NewDataSet xmlns="">
                  <Table>
                    <Importe>120.00</Importe>
                  </Table>
                  <Table>
                    <Importe>35.25</Importe>
                  </Table>
                </NewDataSet>
              </diffgr:diffgram>
            </ObtenerDeudaSocioDSResult>
            """;

        var doc = new XmlDocument();
        doc.LoadXml(xml);

        var (total, pendiente, _) = WsBsDataSetParser.ParseDeuda(
            doc.DocumentElement,
            new SoapDataSetColumnsOptions());

        Assert.True(pendiente);
        Assert.Equal(155.25m, total);
    }
}
