using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Orkin.Cotizador.Core.Application.Catalogos;

/// <summary>
/// Mantiene <c>dbo.TipoCambio</c> alineado con Softland sin que nadie tenga que pedirlo.
/// <para><b>Por qué es automático:</b> el tipo de cambio es un dato que la cotización necesita
/// siempre. Pedirle a quien cotiza que pulse "sincronizar" antes de calcular convierte un dato
/// de entrada en una tarea del usuario, y la consecuencia —un cálculo que falla— aparece lejos
/// del botón que la origina. Aquí el dato ya está cargado cuando la API empieza a responder.</para>
/// <para><b>Por qué la primera vuelta va en <c>StartAsync</c>:</b> los <c>IHostedService</c> se
/// esperan antes de que Kestrel abra el puerto. <see cref="DbInitializer"/> corre primero (está
/// registrado en Infrastructure) y deja las migraciones aplicadas; esta primera sincronización
/// corre justo después y con el histórico completo, así que la primera petición ya encuentra
/// tasas. La periodicidad se deja para <see cref="ExecuteAsync"/> porque esa sí puede correr en
/// segundo plano.</para>
/// <para><b>Por qué el histórico completo en el arranque:</b> el SP es idempotente —compara un
/// hash por fecha/valor y omite lo que no cambió— así que repetirlo en cada reinicio cuesta
/// poco y garantiza la regla H-01 (última tasa con fecha ≤ la de la cotización) aunque falte
/// alguna fecha intermedia. Las vueltas posteriores solo traen la última.</para>
/// <para><b>Por qué no tumba la API si faltan los scripts:</b> si la vista o el SP aún no están
/// creados, se registra una advertencia y el servicio sigue intentando en la siguiente vuelta.
/// Un despliegue a medias no puede dejar la aplicación caída; el formulario muestra la tasa de
/// la vista mientras tanto.</para>
/// </summary>
public sealed class SincronizacionTipoCambioBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _configuracion;
    private readonly TimeProvider _reloj;
    private readonly ILogger<SincronizacionTipoCambioBackgroundService> _log;

    public SincronizacionTipoCambioBackgroundService(
        IServiceScopeFactory scopes,
        IConfiguration configuracion,
        TimeProvider reloj,
        ILogger<SincronizacionTipoCambioBackgroundService> log)
    {
        _scopes = scopes;
        _configuracion = configuracion;
        _reloj = reloj;
        _log = log;
    }

    /// <summary>
    /// Carga el histórico completo antes de abrir el puerto. Es la única parte síncrona del job.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await SincronizarAsync(
            soloUltimo: false,
            etiqueta: "inicial",
            cancellationToken);

        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalo = IntervaloEntreVueltas();

        _log.LogInformation(
            "Sincronización automática de tipos de cambio activa: cada {Minutos} minuto(s).",
            intervalo.TotalMinutes);

        using var temporizador = new PeriodicTimer(intervalo, _reloj);

        while (await temporizador.WaitForNextTickAsync(stoppingToken))
        {
            await SincronizarAsync(
                soloUltimo: true,
                etiqueta: "periódica",
                stoppingToken);
        }
    }

    /// <summary>
    /// Un ámbito por vuelta: el <c>DbContext</c> del job no debe compartir ChangeTracker con una
    /// petición ni con la vuelta siguiente.
    /// </summary>
    private async Task SincronizarAsync(
        bool soloUltimo,
        string etiqueta,
        CancellationToken cancellationToken)
    {
        try
        {
            using var ambito = _scopes.CreateScope();
            var servicio = ambito.ServiceProvider.GetRequiredService<TipoCambioService>();

            var resultado = await servicio.SincronizarAsync(soloUltimo, null, cancellationToken);

            _log.LogInformation(
                "Sincronización {Etiqueta} de tipos de cambio: {Insertados} nuevos, " +
                "{Actualizados} actualizados, {Omitidos} sin cambios. Última: {Fecha} / {Valor}.",
                etiqueta,
                resultado.Insertados,
                resultado.Actualizados,
                resultado.Omitidos,
                resultado.UltimaFecha?.ToString("yyyy-MM-dd") ?? "sin datos",
                resultado.UltimoValor?.ToString("F6") ?? "-");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Apagado normal del host.
        }
        catch (SincronizacionTipoCambioException ex)
        {
            // Falta una pieza del despliegue. No es un fallo del job ni algo que quien cotiza
            // pueda arreglar: el mensaje de la excepción ya dice qué scripts ejecutar.
            _log.LogWarning(
                "Sincronización {Etiqueta} omitida: {Motivo}",
                etiqueta,
                ex.Message);
        }
        catch (Exception ex)
        {
            // Una vuelta fallida no puede tumbar el job. La siguiente lo vuelve a intentar.
            _log.LogError(
                ex,
                "La sincronización {Etiqueta} de tipos de cambio falló; se reintentará.",
                etiqueta);
        }
    }

    /// <summary>
    /// <c>TipoCambio:IntervaloMinutos</c> permite espaciar las vueltas sin recompilar. El tope
    /// inferior evita un bucle que martille la vista cross-DB por un valor mal escrito, y el
    /// superior que el job se quede sin refrescar durante días.
    /// </summary>
    private TimeSpan IntervaloEntreVueltas()
    {
        var valor = _configuracion["TipoCambio:IntervaloMinutos"];
        var minutos = int.TryParse(valor, out var parseado) ? parseado : 60;
        return TimeSpan.FromMinutes(Math.Clamp(minutos, 1, 1440));
    }
}
