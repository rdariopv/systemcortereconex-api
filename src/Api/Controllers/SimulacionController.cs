using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Api.Hubs;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Helpers;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;
using SystemCorteReconex.Infrastructure.Auth;

namespace SystemCorteReconex.Api.Controllers;

/// <summary>
/// Simulador integral en vivo: entorno 10+10 con snap-to-road Itinero alrededor del GPS móvil,
/// transición Corte -> Pago QR -> Reconexión #11 y telemetría GPS cada 2 segundos vía SignalR.
/// </summary>
[ApiController]
[Route("api/simulacion")]
[Authorize]
public sealed class SimulacionController : ControllerBase
{
    private readonly IRepositorioDemo _demoRepo;
    private readonly IRepositorioOrdenes _ordenesRepo;
    private readonly IRepositorioTracking _trackingRepo;
    private readonly IRepositorioOperarios _operariosRepo;
    private readonly IRoutingEngine _routingEngine;
    private readonly IHubContext<MonitoreoHub> _hub;
    private readonly INotificacionReconexionService _notificador;
    private readonly DemoSimulationOptions _options;
    private readonly SoapInstitutionalOptions _soapOptions;

    public SimulacionController(
        IRepositorioDemo demoRepo,
        IRepositorioOrdenes ordenesRepo,
        IRepositorioTracking trackingRepo,
        IRepositorioOperarios operariosRepo,
        IRoutingEngine routingEngine,
        IHubContext<MonitoreoHub> hub,
        INotificacionReconexionService notificador,
        IOptions<DemoSimulationOptions> options,
        IOptions<SoapInstitutionalOptions> soapOptions)
    {
        _demoRepo = demoRepo;
        _ordenesRepo = ordenesRepo;
        _trackingRepo = trackingRepo;
        _operariosRepo = operariosRepo;
        _routingEngine = routingEngine;
        _hub = hub;
        _notificador = notificador;
        _options = options.Value;
        _soapOptions = soapOptions.Value;
    }

    [HttpGet("ultimo-gps-movil")]
    public async Task<ActionResult<UltimoGpsMovilDto>> ObtenerUltimoGpsMovil(CancellationToken ct)
    {
        var ultima = await _demoRepo.ObtenerUltimoGpsMovilRealAsync(ct);
        if (ultima is null)
        {
            return NotFound(new { mensaje = "Aún no existe un reporte GPS de un teléfono real." });
        }

        return Ok(ultima);
    }

    [HttpPost("generar-entorno")]
    public async Task<ActionResult<GenerarEntornoSimulacionResponse>> GenerarEntorno(
        [FromBody] GenerarEntornoSimulacionRequest request,
        CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo/Simulación está deshabilitado en este servidor." });
        }

        var centro = new Coordenada(request.Latitud, request.Longitud);
        if (!centro.EsGeograficamenteValida())
        {
            return BadRequest(new { mensaje = "Coordenadas GPS inválidas." });
        }

        if (!_routingEngine.EstaListo)
        {
            await _routingEngine.InicializarAsync(ct);
        }

        // Reiniciar órdenes de simulaciones previas para entorno limpio
        await _demoRepo.LimpiarOrdenesDemoAsync(_options.PeriodoDemo, ct);

        var cortadorId = request.CortadorPersonaId ?? await _demoRepo.AsegurarOperarioSimuladoAsync(
            "sim_cortador",
            "SIM-CORT-01",
            "Carlos",
            "Cortador (Sim)",
            RolesSistema.Cortador,
            JwtTokenGenerator.HashPassword("Demo2026!"),
            ct);

        var reconectadorId = request.ReconectadorPersonaId ?? await _demoRepo.AsegurarOperarioSimuladoAsync(
            "sim_reconectador",
            "SIM-RECON-01",
            "Lucía",
            "Reconectador (Sim)",
            RolesSistema.Reconectador,
            JwtTokenGenerator.HashPassword("Demo2026!"),
            ct);

        var nombreCortador = await _demoRepo.ObtenerNombrePersonaAsync(cortadorId, ct) ?? "Operario Cortador";
        var nombreReconectador = await _demoRepo.ObtenerNombrePersonaAsync(reconectadorId, ct) ?? "Operario Reconectador";

        var seed = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 100_000);

        // Separar subsectores paralelos (~460 m entre sí sobre calles aledañas distintas) para que roja y azul no se encimen
        var centroCortador = DesplazarMetros(centro, metrosNorte: -110.0, metrosEste: -210.0);
        var centroReconectador = DesplazarMetros(centro, metrosNorte: 110.0, metrosEste: 210.0);

        var inicioCortador = ResolverInicioConectado(centroCortador, puntoExcluir: null, minSeparacionMetros: 0);
        var inicioReconectador = ResolverInicioConectado(centroReconectador, puntoExcluir: inicioCortador, minSeparacionMetros: 150.0);

        var ordenesCortador = GenerarOrdenesEnSectorParalelo(
            centro,
            inicioCortador,
            cantidad: 10,
            TipoOrden.Corte,
            cortadorId,
            seedBase: 810_000 + seed * 10,
            anguloInicioRad: Math.PI * 0.65,
            anguloFinRad: Math.PI * 1.85,
            puntosExcluidos: Array.Empty<Coordenada>());

        var coordsCortador = ordenesCortador
            .Select(o => o.UbicacionSnapped ?? o.UbicacionOriginal)
            .ToList();

        var ordenesReconectador = GenerarOrdenesEnSectorParalelo(
            centro,
            inicioReconectador,
            cantidad: 10,
            TipoOrden.Reconexion,
            reconectadorId,
            seedBase: 860_000 + seed * 10,
            anguloInicioRad: -Math.PI * 0.35,
            anguloFinRad: Math.PI * 0.55,
            puntosExcluidos: coordsCortador);

        var guardadasCorte = await _demoRepo.SembrarOrdenesDemoAsync(ordenesCortador, ct);
        var guardadasRecon = await _demoRepo.SembrarOrdenesDemoAsync(ordenesReconectador, ct);

        var dtosCorte = guardadasCorte.Select(o => o.ToMovilDto()).ToList();
        var dtosRecon = guardadasRecon.Select(o => o.ToMovilDto()).ToList();

        var rutaCortador = CalcularGeometriaRuta(inicioCortador, dtosCorte);
        var rutaRecon = CalcularGeometriaRuta(inicioReconectador, dtosRecon);

        // Posición inicial de ambos operarios sobre sus calles paralelas de partida (sin encimarse)
        await RegistrarYNotificarGpsAsync(cortadorId, nombreCortador, RolesSistema.Cortador, inicioCortador.Latitud, inicioCortador.Longitud, ct);
        await RegistrarYNotificarGpsAsync(reconectadorId, nombreReconectador, RolesSistema.Reconectador, inicioReconectador.Latitud, inicioReconectador.Longitud, ct);

        if (dtosRecon.Count > 0)
        {
            await _notificador.NotificarNuevasReconexionesAsync(dtosRecon, ct);
        }

        var response = new GenerarEntornoSimulacionResponse(
            centro.Latitud,
            centro.Longitud,
            new OperarioSimuladoResumenDto(
                cortadorId,
                "sim_cortador",
                nombreCortador,
                RolesSistema.Cortador,
                dtosCorte,
                rutaCortador,
                inicioCortador.Latitud,
                inicioCortador.Longitud),
            new OperarioSimuladoResumenDto(
                reconectadorId,
                "sim_reconectador",
                nombreReconectador,
                RolesSistema.Reconectador,
                dtosRecon,
                rutaRecon,
                inicioReconectador.Latitud,
                inicioReconectador.Longitud));

        await _hub.Clients.All.SendAsync("EntornoSimulacionGenerado", response, ct);
        return Ok(response);
    }

    [HttpPost("transicionar-corte")]
    public async Task<ActionResult<TransicionarCorteResponse>> TransicionarCorteAReconexion(
        [FromBody] TransicionarCorteRequest? request,
        CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo/Simulación está deshabilitado." });
        }

        Orden? corteObjetivo = null;
        if (request?.OrdenCorteId is long explicitId)
        {
            corteObjetivo = await _ordenesRepo.ObtenerPorIdAsync(explicitId, ct);
        }
        else
        {
            var cortadorId = await _demoRepo.AsegurarOperarioSimuladoAsync(
                "sim_cortador", "SIM-CORT-01", "Carlos", "Cortador (Sim)",
                RolesSistema.Cortador, JwtTokenGenerator.HashPassword("Demo2026!"), ct);
            var activasCortador = await _demoRepo.ObtenerOrdenesDemoPorPersonaAsync(cortadorId, TipoOrden.Corte, _options.PeriodoDemo, ct);
            corteObjetivo = activasCortador.FirstOrDefault();
        }

        if (corteObjetivo is null)
        {
            return NotFound(new { mensaje = "No hay órdenes de corte activas para transicionar." });
        }

        var coordCorte = corteObjetivo.UbicacionSnapped ?? corteObjetivo.UbicacionOriginal;

        // 1. Marcar el suministro como Cortado (Ejecutada)
        await _ordenesRepo.RegistrarEjecucionAsync(
            corteObjetivo.OrdenId,
            lectura: 3450,
            observacion: "Cortado en simulación en vivo",
            fotoRuta: "uploads/evidencias/sim_corte_demo.jpg",
            ubicacion: coordCorte,
            validadoOffline: false,
            fechaEjecucionUtc: DateTime.UtcNow,
            ct);

        // 2. Registrar auditoría de Pago QR validado (disparador de reconexión según regla de negocio)
        await _ordenesRepo.RegistrarAuditoriaQrAsync(new AuditoriaQr
        {
            OrdenId = corteObjetivo.OrdenId,
            CodigoSocio = corteObjetivo.CodigoSocio,
            TipoValidacion = TipoValidacionQr.JustInTime,
            WebMethodInvocado = _soapOptions.ValidacionPagoWebMethod,
            PagoDetectado = true,
            ValidadoOffline = false,
            DetalleRespuesta = "Pago QR validado tras corte -> transición automática a Reconexión #11",
            UbicacionOperario = coordCorte,
            FechaConsulta = DateTime.UtcNow
        }, ct);

        // 3. Asignar nueva orden de Reconexión (#11) al Operario Reconectador
        var reconectadorId = request?.ReconectadorPersonaId ?? await _demoRepo.AsegurarOperarioSimuladoAsync(
            "sim_reconectador", "SIM-RECON-01", "Lucía", "Reconectador (Sim)",
            RolesSistema.Reconectador, JwtTokenGenerator.HashPassword("Demo2026!"), ct);

        var actualesRecon = await _demoRepo.ObtenerOrdenesDemoPorPersonaAsync(reconectadorId, TipoOrden.Reconexion, _options.PeriodoDemo, ct);
        var secuenciaNueva = Math.Max(11, actualesRecon.Count + 1);

        var nuevaReconexion = new Orden
        {
            TipoOrden = TipoOrden.Reconexion,
            NumeroOrdenWs = corteObjetivo.NumeroOrdenWs + 100_000,
            CodigoSocio = corteObjetivo.CodigoSocio,
            CodigoRuta = corteObjetivo.CodigoRuta,
            Periodo = _options.PeriodoDemo,
            Medidor = corteObjetivo.Medidor,
            ClienteNombre = $"{corteObjetivo.ClienteNombre ?? "Socio"} (Pago QR Validado)",
            Direccion = corteObjetivo.Direccion,
            DeudaReferencial = 0m,
            UbicacionOriginal = coordCorte,
            UbicacionSnapped = coordCorte,
            ZonaId = corteObjetivo.ZonaId,
            PersonaAsignadaId = reconectadorId,
            Estado = EstadoOrden.Asignada,
            Prioridad = PrioridadOrden.Alta,
            OrdenRutaSecuencia = secuenciaNueva,
            FechaIngesta = DateTime.UtcNow,
            FechaActualizacion = DateTime.UtcNow
        };

        var guardadaRecon = await _ordenesRepo.InsertarReconexionEnVivoAsync(nuevaReconexion, ct);
        var dtoNuevaRecon = guardadaRecon.ToMovilDto() with { OrdenRutaSecuencia = secuenciaNueva };

        var actualesConNueva = await _demoRepo.ObtenerOrdenesDemoPorPersonaAsync(reconectadorId, TipoOrden.Reconexion, _options.PeriodoDemo, ct);

        Coordenada inicioRaw;
        if (request?.ReconectadorLat is double rLat && request?.ReconectadorLon is double rLon)
        {
            inicioRaw = new Coordenada(rLat, rLon);
        }
        else
        {
            var ultimas = await _trackingRepo.ObtenerUltimasUbicacionesAsync(ct);
            var gpsRecon = ultimas.FirstOrDefault(u => u.PersonaId == reconectadorId);
            if (gpsRecon is not null)
            {
                inicioRaw = new Coordenada(gpsRecon.Latitud, gpsRecon.Longitud);
            }
            else if (request?.CentroLat is double cLat && request?.CentroLon is double cLon)
            {
                inicioRaw = DesplazarMetros(new Coordenada(cLat, cLon), metrosNorte: 110.0, metrosEste: 210.0);
            }
            else
            {
                inicioRaw = coordCorte;
            }
        }

        var inicioRuta = ResolverInicioConectado(inicioRaw, puntoExcluir: null, minSeparacionMetros: 0);

        var ordenadasShortest = GeoRouteOptimizerHelper.OptimizarRutaMasCorta(
            inicioRuta,
            actualesConNueva,
            o => o.UbicacionSnapped ?? o.UbicacionOriginal);

        var listaActualizada = ordenadasShortest
            .Select((o, idx) => o.ToMovilDto() with
            {
                OrdenRutaSecuencia = o.OrdenId == guardadaRecon.OrdenId ? secuenciaNueva : (idx + 1)
            })
            .ToList();

        var geometriaActualizada = CalcularGeometriaRuta(inicioRuta, listaActualizada);

        var response = new TransicionarCorteResponse(
            corteObjetivo.OrdenId,
            dtoNuevaRecon,
            listaActualizada,
            geometriaActualizada);

        await _notificador.NotificarNuevasReconexionesAsync(new[] { dtoNuevaRecon }, ct);
        await _hub.Clients.All.SendAsync("TransicionCorteAReconexion", response, ct);

        return Ok(response);
    }

    [HttpPost("tick-gps")]
    public async Task<IActionResult> TickGpsSimulacion(
        [FromBody] TickSimulacionGpsRequest request,
        CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo/Simulación está deshabilitado." });
        }

        foreach (var pos in request.Posiciones)
        {
            var coord = new Coordenada(pos.Latitud, pos.Longitud);
            if (!coord.EsGeograficamenteValida()) continue;

            var roles = await _operariosRepo.ObtenerRolesPersonaAsync(pos.PersonaId, ct);
            var nombre = await _demoRepo.ObtenerNombrePersonaAsync(pos.PersonaId, ct) ?? $"Operario #{pos.PersonaId}";
            var rolPrincipal = roles.FirstOrDefault() ?? RolesSistema.Hibrido;

            await RegistrarYNotificarGpsAsync(
                pos.PersonaId,
                nombre,
                rolPrincipal,
                pos.Latitud,
                pos.Longitud,
                ct,
                pos.VelocidadKmh,
                pos.PrecisionMetros,
                pos.BateriaPorcentaje,
                roles);
        }

        return NoContent();
    }

    [HttpPost("limpiar")]
    public async Task<ActionResult<LimpiarDemoResponse>> Limpiar(CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo/Simulación está deshabilitado." });
        }

        var res = await _demoRepo.LimpiarOrdenesDemoAsync(_options.PeriodoDemo, ct);
        return Ok(res);
    }

    private List<Orden> GenerarOrdenesEnSectorParalelo(
        Coordenada centroGlobal,
        Coordenada inicioSector,
        int cantidad,
        TipoOrden tipo,
        int personaId,
        int seedBase,
        double anguloInicioRad,
        double anguloFinRad,
        IReadOnlyList<Coordenada> puntosExcluidos)
    {
        var lista = new List<Orden>(cantidad);
        var puntosPropios = new List<Coordenada>(cantidad);
        var cosLat = Math.Max(0.2, Math.Cos(centroGlobal.Latitud * Math.PI / 180.0));
        var rnd = new Random(seedBase);

        for (var i = 0; i < cantidad; i++)
        {
            Coordenada? snappedFinal = null;
            Coordenada? fallbackOrig = null;

            var fraccion = cantidad <= 1 ? 0.5 : (double)i / (cantidad - 1);
            var anguloBase = anguloInicioRad + fraccion * (anguloFinRad - anguloInicioRad);

            for (var intento = 0; intento < 18; intento++)
            {
                // Alternar bandas radiales entre 540 m y 1,460 m para distribuir manzanos paralelos
                var banda = ((i % 3) * 290.0) + 560.0 + (intento * 45.0);
                var radioMetros = Math.Clamp((banda % 920.0) + 520.0 + rnd.Next(-35, 36), 520.0, 1480.0);

                var jitterAngular = ((intento % 2 == 0 ? 1 : -1) * (intento / 2) * 0.11);
                var angulo = anguloBase + jitterAngular;
                var dLat = (radioMetros * Math.Cos(angulo)) / 111_320.0;
                var dLon = (radioMetros * Math.Sin(angulo)) / (111_320.0 * cosLat);
                var candidata = new Coordenada(
                    Math.Round(centroGlobal.Latitud + dLat, 6),
                    Math.Round(centroGlobal.Longitud + dLon, 6));

                fallbackOrig ??= candidata;

                var snap = _routingEngine.SnapToRoad(candidata, radioBusquedaMetros: 350);
                if (!snap.Exitoso || snap.UbicacionSnapped is not Coordenada snapped)
                {
                    continue;
                }

                var distGlobal = DistanciaMetros(centroGlobal, snapped);
                if (distGlobal is < 460.0 or > 1620.0)
                {
                    continue;
                }

                // Evitar encimamiento con puntos del otro perfil (>= 140m en primeros intentos, >= 95m en fallback)
                var sepCruzadaMin = intento < 12 ? 140.0 : 95.0;
                if (puntosExcluidos.Any(e => DistanciaMetros(e, snapped) < sepCruzadaMin))
                {
                    continue;
                }

                // Evitar apilar paradas propias en la misma esquina
                var sepPropiaMin = intento < 12 ? 85.0 : 40.0;
                if (puntosPropios.Any(p => DistanciaMetros(p, snapped) < sepPropiaMin))
                {
                    continue;
                }

                var rutaPrueba = _routingEngine.CalcularRutaBase(new[] { inicioSector, snapped });
                if (rutaPrueba.Exitoso)
                {
                    snappedFinal = snapped;
                    fallbackOrig = candidata;
                    break;
                }
            }

            var ubicOrig = fallbackOrig ?? inicioSector;
            var ubicSnap = snappedFinal ?? ubicOrig;
            puntosPropios.Add(ubicSnap);
            var esCorte = tipo == TipoOrden.Corte;

            lista.Add(new Orden
            {
                TipoOrden = tipo,
                NumeroOrdenWs = seedBase + i + 1,
                CodigoSocio = (esCorte ? 60_000 : 65_000) + i + 1,
                CodigoRuta = esCorte ? 901 : 902,
                Periodo = _options.PeriodoDemo,
                Medidor = esCorte ? $"SIM-C-{i + 1:D2}" : $"SIM-R-{i + 1:D2}",
                ClienteNombre = esCorte ? $"Domicilio Corte #{i + 1}" : $"Domicilio Reconexión #{i + 1}",
                Direccion = esCorte ? $"Calle Sector Corte #{i + 1}" : $"Calle Paralela Reconexión #{i + 1}",
                DeudaReferencial = esCorte ? 210m + (i * 35m) : 0m,
                UbicacionOriginal = ubicOrig,
                UbicacionSnapped = ubicSnap,
                PersonaAsignadaId = personaId,
                Estado = EstadoOrden.Asignada,
                Prioridad = esCorte ? PrioridadOrden.Normal : PrioridadOrden.Alta,
                OrdenRutaSecuencia = i + 1,
                FechaIngesta = DateTime.UtcNow,
                FechaActualizacion = DateTime.UtcNow
            });
        }

        // Reordenar por ruta más corta (Vecino Más Cercano + 2-Opt) desde el inicio propio del sector
        var optimizadas = GeoRouteOptimizerHelper.OptimizarRutaMasCorta(
            inicioSector,
            lista,
            o => o.UbicacionSnapped ?? o.UbicacionOriginal);

        for (var idx = 0; idx < optimizadas.Count; idx++)
        {
            optimizadas[idx].OrdenRutaSecuencia = idx + 1;
        }

        return optimizadas;
    }

    private Coordenada ResolverInicioConectado(
        Coordenada centroSector,
        Coordenada? puntoExcluir,
        double minSeparacionMetros)
    {
        if (!_routingEngine.EstaListo)
        {
            return centroSector;
        }

        var referenciaNorte = DesplazarMetros(centroSector, metrosNorte: 600.0, metrosEste: 0.0);
        var refSnap = _routingEngine.SnapToRoad(referenciaNorte, 400);
        var destinoPrueba = refSnap.Exitoso && refSnap.UbicacionSnapped is Coordenada rs ? rs : referenciaNorte;

        var candidatos = new List<Coordenada>();
        var snapCentro = _routingEngine.SnapToRoad(centroSector, 350);
        if (snapCentro.Exitoso && snapCentro.UbicacionSnapped is Coordenada sc)
        {
            candidatos.Add(sc);
        }

        double[] radios = [90.0, 180.0, 280.0];
        foreach (var r in radios)
        {
            for (var k = 0; k < 4; k++)
            {
                var ang = k * (Math.PI / 2.0);
                var cand = DesplazarMetros(centroSector, r * Math.Cos(ang), r * Math.Sin(ang));
                var s = _routingEngine.SnapToRoad(cand, 300);
                if (s.Exitoso && s.UbicacionSnapped is Coordenada sn)
                {
                    candidatos.Add(sn);
                }
            }
        }

        foreach (var cand in candidatos)
        {
            if (puntoExcluir is Coordenada excluir && DistanciaMetros(cand, excluir) < minSeparacionMetros)
            {
                continue;
            }

            if (_routingEngine.CalcularRutaBase(new[] { cand, destinoPrueba }).Exitoso)
            {
                return cand;
            }
        }

        foreach (var cand in candidatos)
        {
            if (_routingEngine.CalcularRutaBase(new[] { cand, destinoPrueba }).Exitoso)
            {
                return cand;
            }
        }

        return candidatos.FirstOrDefault(centroSector);
    }

    private static Coordenada DesplazarMetros(Coordenada origen, double metrosNorte, double metrosEste)
    {
        var cosLat = Math.Max(0.2, Math.Cos(origen.Latitud * Math.PI / 180.0));
        return new Coordenada(
            Math.Round(origen.Latitud + (metrosNorte / 111_320.0), 6),
            Math.Round(origen.Longitud + (metrosEste / (111_320.0 * cosLat)), 6));
    }

    private IReadOnlyList<double[]> CalcularGeometriaRuta(Coordenada inicio, IReadOnlyList<OrdenMovilDto> ordenes)
    {
        if (ordenes.Count == 0)
        {
            return Array.Empty<double[]>();
        }

        var puntos = new List<Coordenada>(ordenes.Count + 1) { inicio };
        puntos.AddRange(ordenes.Select(o => new Coordenada(o.Latitud, o.Longitud)));

        if (_routingEngine.EstaListo)
        {
            var rutaItinero = _routingEngine.CalcularRutaBase(puntos);
            if (rutaItinero.Exitoso && rutaItinero.Geometria.Count >= 2)
            {
                return rutaItinero.Geometria.Select(c => new[] { c.Latitud, c.Longitud }).ToList();
            }
        }

        return puntos.Select(c => new[] { c.Latitud, c.Longitud }).ToList();
    }

    private async Task RegistrarYNotificarGpsAsync(
        int personaId,
        string nombre,
        string rolPrincipal,
        double lat,
        double lon,
        CancellationToken ct,
        decimal? vel = 26m,
        decimal? prec = 4m,
        byte? bat = 95,
        IReadOnlyList<string>? rolesOverride = null)
    {
        await _trackingRepo.RegistrarUbicacionAsync(
            personaId,
            new ReporteUbicacionRequest(lat, lon, vel, prec, bat),
            ct);

        var roles = rolesOverride ?? new[] { rolPrincipal };
        var payload = new OperarioUbicacionEnVivoDto(
            personaId,
            nombre,
            roles,
            lat,
            lon,
            vel,
            prec,
            bat,
            DateTime.UtcNow);

        await _hub.Clients.All.SendAsync("UbicacionActualizada", payload, ct);
    }

    private static double DistanciaMetros(Coordenada a, Coordenada b)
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
}
