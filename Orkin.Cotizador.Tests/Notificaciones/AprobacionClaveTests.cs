using Orkin.Cotizador.Core.Application.Notificaciones;

namespace Orkin.Cotizador.Tests.Notificaciones;

/// <summary>
/// La bandeja no tiene columnas nuevas: la acción, el registro y el token salen de
/// <c>ClaveNegocio</c>. Si este contrato se rompe, el botón del correo y el del panel dejan de
/// saber qué deben hacer, así que se prueba como contrato y no como detalle de implementación.
/// </summary>
public sealed class AprobacionClaveTests
{
    private static readonly Guid Solicitante = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid Notificacion = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public void Una_solicitud_de_plantilla_dice_que_hay_que_aprobar()
    {
        var clave = AprobacionClave.Solicitar(
            AprobacionClave.Plantilla, "1042", Solicitante, Notificacion);

        var leida = AprobacionClave.Leer(clave);

        Assert.NotNull(leida);
        Assert.True(leida.EsSolicitud);
        Assert.Equal(AprobacionClave.Plantilla, leida.Entidad);
        Assert.Equal("1042", leida.Registro);
        Assert.Equal(Solicitante.ToString("N"), leida.Solicitante);
        Assert.Equal(Notificacion, leida.NotificacionId);
        Assert.Null(leida.Token);
        Assert.Equal("APROBAR_PLANTILLA", leida.AccionCodigo);
    }

    [Fact]
    public void Una_solicitud_de_desbloqueo_de_plantilla_dice_que_hay_que_autorizar()
    {
        var clave = AprobacionClave.Solicitar(
            AprobacionClave.DesbloqueoPlantilla, "1042", Solicitante, Notificacion);

        var leida = AprobacionClave.Leer(clave);

        Assert.NotNull(leida);
        Assert.True(leida.EsSolicitud);
        Assert.Equal(AprobacionClave.DesbloqueoPlantilla, leida.Entidad);
        Assert.Equal("AUTORIZAR_DESBLOQUEO_PLANTILLA", leida.AccionCodigo);
    }

    [Fact]
    public void La_respuesta_de_desbloqueo_de_plantilla_lleva_el_token()
    {
        var clave = AprobacionClave.Responder(
            AprobacionClave.DesbloqueoPlantilla, "1042", Solicitante, Notificacion, "482715");

        var leida = AprobacionClave.Leer(clave);

        Assert.NotNull(leida);
        Assert.False(leida.EsSolicitud);
        Assert.Equal("482715", leida.Token);
        Assert.Equal("USAR_TOKEN_PLANTILLA", leida.AccionCodigo);
    }

    [Fact]
    public void Una_solicitud_de_requisa_dice_que_hay_que_autorizar()
    {
        var clave = AprobacionClave.Solicitar(
            AprobacionClave.Requisa, "000413", Solicitante, Notificacion);

        var leida = AprobacionClave.Leer(clave);

        Assert.NotNull(leida);
        Assert.Equal("AUTORIZAR_REQUISA", leida.AccionCodigo);
        Assert.Equal("000413", leida.Registro);
    }

    [Fact]
    public void La_respuesta_de_requisa_lleva_el_token_y_su_accion()
    {
        var clave = AprobacionClave.Responder(
            AprobacionClave.Requisa, "000413", Solicitante, Notificacion, "482715");

        var leida = AprobacionClave.Leer(clave);

        Assert.NotNull(leida);
        Assert.False(leida.EsSolicitud);
        Assert.Equal("482715", leida.Token);
        Assert.Equal("USAR_TOKEN_REQUISA", leida.AccionCodigo);
    }

    [Fact]
    public void La_respuesta_de_plantilla_no_lleva_token()
    {
        var clave = AprobacionClave.Responder(
            AprobacionClave.Plantilla, "1042", Solicitante, Notificacion);

        var leida = AprobacionClave.Leer(clave);

        Assert.NotNull(leida);
        Assert.Null(leida.Token);
        Assert.Equal("VER_PLANTILLA", leida.AccionCodigo);
    }

    [Fact]
    public void La_clave_cabe_en_la_columna_aunque_el_usuario_tenga_un_correo_largo()
    {
        // Guardar el correo en la clave ocupaba hasta 256 caracteres y el Recortar(200) se comía
        // el id de la notificación. El Guid del solicitante mantiene la clave corta y estable.
        var clave = AprobacionClave.Solicitar(
            AprobacionClave.Requisa,
            "000413",
            Solicitante,
            Notificacion);

        Assert.True(clave.Length <= 200);
        Assert.NotNull(AprobacionClave.Leer(clave));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("VISITA|123|456|correo@orkin.com.ni")]
    [InlineData("APROBACION|SOL|DESCONOCIDO|1|11111111222233334444555555555555|-|aaaaaaaabbbbccccddddeeeeeeeeeeee")]
    [InlineData("APROBACION|SOL|REQUISA|000413|no-es-guid|-|aaaaaaaabbbbccccddddeeeeeeeeeeee")]
    public void Un_aviso_que_no_es_una_solicitud_no_tiene_accion(string? clave)
    {
        Assert.Null(AprobacionClave.Leer(clave));
    }

    [Fact]
    public void El_correo_de_aprobador_lleva_el_enlace_profundo_y_el_registro_encoded()
    {
        var cuerpo = PlantillasCorreo.SolicitudAprobacion(
            AprobacionClave.Plantilla,
            "1042",
            "Cliente & Hijos",
            "Ana Pérez",
            "https://192.168.1.25/",
            Notificacion);

        Assert.Contains("https://192.168.1.25/notificaciones?abrir=" +
                        Notificacion.ToString("N"), cuerpo, StringComparison.Ordinal);
        Assert.Contains("Cliente &amp; Hijos", cuerpo, StringComparison.Ordinal);
        Assert.Contains("Aprobar plantilla", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_correo_de_desbloqueo_lleva_el_enlace_de_la_plantilla_y_no_el_de_requisa()
    {
        var cuerpo = PlantillasCorreo.SolicitudAprobacion(
            AprobacionClave.DesbloqueoPlantilla,
            "1042",
            "Cliente & Hijos",
            "Ana Pérez",
            "https://192.168.1.25/",
            Notificacion);

        Assert.Contains("https://192.168.1.25/plantillas?registro=1042", cuerpo, StringComparison.Ordinal);
        Assert.DoesNotContain("/requisas", cuerpo, StringComparison.Ordinal);
        Assert.Contains("Autorizar desbloqueo", cuerpo, StringComparison.Ordinal);
    }

    [Fact]
    public void El_correo_de_confirmacion_muestra_el_token_y_su_vencimiento()
    {
        var vence = new DateTime(2026, 11, 29, 15, 30, 0, DateTimeKind.Utc);

        var cuerpo = PlantillasCorreo.AprobacionConcedida(
            AprobacionClave.Requisa,
            "000413",
            "Gerente",
            "https://192.168.1.25",
            "482715",
            vence);

        Assert.Contains("482715", cuerpo, StringComparison.Ordinal);
        Assert.Contains("vence ", cuerpo, StringComparison.Ordinal);
        Assert.Contains("https://192.168.1.25/requisas?registro=000413", cuerpo, StringComparison.Ordinal);
    }
}
