using System.Globalization;

using Orkin.Cotizador.Core.Application.Reportes;

using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Orkin.Cotizador.Api.Reportes;

/// <summary>
/// Genera el PDF de un reporte del WinForms a partir del dataset que devolvió el SP legacy.
/// No recalcula ni reordena: las columnas y los valores son los del SP, con encabezados
/// legibles y el bloque de firmas de <c>vvTipodeDocumentosFirma</c> (<c>CODIGO = '0003'</c>).
/// </summary>
public sealed class GeneradorPdfReporte
{
    private const string RojoCorporativo = "#E31837";
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-ES");

    /// <summary>Genera los bytes del PDF listos para descargar.</summary>
    public byte[] Generar(ReporteResultado resultado)
    {
        if (string.Equals(resultado.Definicion.Clave, "orden", StringComparison.OrdinalIgnoreCase))
        {
            return GenerarOrdenTrabajo(resultado);
        }

        return GenerarGenerico(resultado);
    }

    private byte[] GenerarGenerico(ReporteResultado resultado) => Document.Create(documento =>
    {
        documento.Page(pagina =>
        {
            pagina.Size(resultado.Definicion.Landscape
                ? PageSizes.A4.Landscape()
                : PageSizes.A4);
            pagina.Margin(1, QuestPDF.Infrastructure.Unit.Centimetre);

            pagina.Header().Column(cabecera =>
            {
                cabecera.Item().Row(fila =>
                {
                    fila.RelativeItem().Text("ORKIN")
                        .FontSize(20).Bold().FontColor(RojoCorporativo);
                    fila.RelativeItem().AlignRight().Column(datos =>
                    {
                        datos.Item().Text(resultado.Definicion.Nombre.ToUpperInvariant())
                            .FontSize(11).Bold();
                        datos.Item().Text($"Emitido el {DateTime.Now:dd/MM/yyyy HH:mm}")
                            .FontSize(8).FontColor("#666666");
                    });
                });
                cabecera.Item().PaddingTop(4).Height(2).Background(RojoCorporativo);
            });

            pagina.Content().PaddingVertical(10).Column(contenido =>
            {
                contenido.Item().Text(resultado.Definicion.Descripcion)
                    .FontSize(9).FontColor("#555555");
                contenido.Item().PaddingTop(2).Text(resultado.Subtitulo)
                    .FontSize(9).Bold();
                contenido.Item().PaddingTop(2).Text($"{resultado.Filas.Count} filas")
                    .FontSize(8).FontColor("#888888");

                contenido.Item().PaddingTop(8).Table(tabla =>
                {
                    var columnas = resultado.Definicion.Columnas;
                    tabla.ColumnsDefinition(definicion =>
                    {
                        foreach (var columna in columnas)
                        {
                            definicion.RelativeColumn(
                                columna.Titulo.Length > 14 ? 2 : 1);
                        }
                    });

                    tabla.Header(cabecera =>
                    {
                        foreach (var columna in columnas)
                        {
                            cabecera.Cell().Background("#F5F5F5").Padding(3)
                                .Text(columna.Titulo).FontSize(7).Bold();
                        }
                    });

                    var numero = 0;
                    foreach (var fila in resultado.Filas)
                    {
                        numero++;
                        var fondo = numero % 2 == 0 ? "#FAFAFA" : "#FFFFFF";
                        foreach (var columna in columnas)
                        {
                            var valor = fila.TryGetValue(columna.Clave, out var contenidoCelda)
                                ? contenidoCelda
                                : null;
                            tabla.Cell().Background(fondo).Padding(3)
                                .Text(Formato(valor)).FontSize(7);
                        }
                    }
                });

                contenido.Item().PaddingTop(16).Column(firmas =>
                {
                    firmas.Item().Text("Firmas").FontSize(10).Bold().FontColor(RojoCorporativo);
                    var bloque = resultado.Firmas.OrderBy(f => f.Orden).ToList();
                    if (bloque.Count == 0)
                    {
                        firmas.Item().PaddingTop(4).Text("No hay firmas configuradas para el documento 0003.")
                            .FontSize(8).FontColor("#888888");
                        return;
                    }

                    firmas.Item().PaddingTop(6).Row(fila =>
                    {
                        foreach (var firma in bloque)
                        {
                            fila.RelativeItem().PaddingRight(12).Column(celda =>
                            {
                                celda.Item().Text(firma.Nombre).FontSize(9).Bold();
                                celda.Item().Text(firma.Cargo).FontSize(8).FontColor("#666666");
                                celda.Item().PaddingTop(14).Height(1).Background("#999999");
                                celda.Item().PaddingTop(2).Text("Firma:").FontSize(7).FontColor("#999999");
                            });
                        }
                    });
                });
            });

            pagina.Footer().Row(pie =>
            {
                pie.RelativeItem().Text(
                        "ORKIN · Los códigos se muestran con su descripción")
                    .FontSize(7).FontColor("#999999");
                pie.RelativeItem().AlignRight().Text($"Reporte: {resultado.Definicion.Nombre}")
                    .FontSize(7).FontColor("#999999");
            });
        });
    }).GeneratePdf();

    /// <summary>
    /// Formato de impresión de la OT tomado de los PDFs legacy (muestras de Echamorro).
    /// Usa los mismos campos del SP <c>SINCO_IMPRIMIR_ORDENE_DE_TRABAJO</c>; no inventa datos.
    /// </summary>
    private byte[] GenerarOrdenTrabajo(ReporteResultado resultado) => Document.Create(documento =>
    {
        documento.Page(pagina =>
        {
            pagina.Size(PageSizes.Letter);
            pagina.Margin(0.7f, QuestPDF.Infrastructure.Unit.Centimetre);
            pagina.DefaultTextStyle(x => x.FontSize(8));

            var primera = resultado.Filas.FirstOrDefault() ?? new Dictionary<string, object?>();
            string Dato(string clave) => Formato(primera.TryGetValue(clave, out var v) ? v : null);
            string DatoFila(Dictionary<string, object?> f, string clave) =>
                Formato(f.TryGetValue(clave, out var v) ? v : null);

            var numero = Dato("ORDEN_NUMERO");
            var fecha = Dato("FECHA_ORDEN");
            var hora = Dato("HORA");
            var cliente = Dato("CLIENTE");
            var nombreCliente = Dato("NOMBRE_CLIENTE");
            var direccion = Dato("DIRECCION");
            var locacion = Dato("LOCACION");
            var locacionNombre = Dato("LOCACION_NOMBRE");
            var contacto = Dato("CONTACTO");
            var telefono = Dato("TELEFONO");
            var servicio = Dato("CODIGO_SERVICIO");
            var nombreServicio = Dato("NOMBRE_SERVICIO");
            var frecuencia = Dato("CODIGO_FRECUENCIA");
            var nombreFrecuencia = Dato("NOMBRE_FRECUENCIA");
            var descripcionTrabajo = Dato("DESCRIP_TRABAJO");
            var instrucciones = Dato("INSTRUCCIONES");

            pagina.Content().Column(col =>
            {
                // Encabezado
                col.Item().Row(fila =>
                {
                    fila.RelativeItem().Column(izq =>
                    {
                        // Bloque del logo + World's Best centrado exactamente debajo del logo
                        izq.Item().Row(logoRow =>
                        {
                            logoRow.ConstantItem(120).Column(logoCol =>
                            {
                                var rutaLogo = Path.Combine(AppContext.BaseDirectory, "Resources", "LogoOrkin.png");
                                if (File.Exists(rutaLogo))
                                {
                                    var logoBytes = File.ReadAllBytes(rutaLogo);
                                    logoCol.Item().AlignCenter().Width(110).Image(logoBytes).FitArea();
                                }

                                logoCol.Item().PaddingTop(2).AlignCenter().Text("World's Best")
                                    .FontSize(10).Italic().FontColor(RojoCorporativo).Bold();
                            });
                            logoRow.RelativeItem(); // relleno para que no ocupe todo el ancho
                        });

                        // Datos del cliente debajo del logo
                        izq.Item().PaddingTop(8).Text(t =>
                        {
                            t.Span("CLIENTE       : ").SemiBold();
                            t.Span($"{cliente} - {nombreCliente}");
                        });
                        izq.Item().Text(t => { t.Span("DIRECCION : ").SemiBold(); t.Span(direccion); });
                        izq.Item().Text(t => { t.Span("LOCACION  : ").SemiBold(); t.Span($"{locacion} - {locacionNombre}"); });
                        izq.Item().Text(t =>
                        {
                            t.Span("CONTACTO : ").SemiBold();
                            var tel = telefono == "—" ? string.Empty : $"( {telefono} )";
                            t.Span($"{contacto}{tel}");
                        });
                        izq.Item().Text(t => { t.Span("SERVICIO    : ").SemiBold(); t.Span($"({servicio} - {nombreServicio} )"); });
                    });

                    // 2. COLUMNA CENTRAL: más arriba
                    fila.RelativeItem().AlignTop().PaddingTop(12).AlignCenter().Text("Orden De Trabajo")
                        .FontSize(18).Bold();

                    // 3. COLUMNA DERECHA
                    fila.ConstantItem(170).Column(der =>
                    {
                        der.Item().AlignRight().Border(1).BorderColor(Colors.Black).PaddingHorizontal(8).PaddingVertical(2).Text(t =>
                        {
                            t.Span("Número:  ").SemiBold().FontSize(8);
                            t.Span(numero).FontSize(11).Bold().FontColor(RojoCorporativo);
                        });

                        der.Item().PaddingTop(16).AlignRight().Text(t => { t.Span("Fecha:  ").SemiBold(); t.Span(fecha).FontColor(RojoCorporativo); });
                        der.Item().AlignRight().Text(t => { t.Span("Hora  :  ").SemiBold(); t.Span(hora).FontColor(RojoCorporativo); });
                    });
                });

                col.Item().PaddingTop(10).Row(fila =>
                {
                    fila.RelativeItem().Text(t => { t.Span("Descripción de trabajo a Realizar ").SemiBold(); });
                    fila.RelativeItem().Text(t =>
                    {
                        t.Span("Frecuencia: ").SemiBold();
                        t.Span($"({frecuencia} - {nombreFrecuencia} )");
                    });
                });
                col.Item().PaddingTop(2).Text(descripcionTrabajo).FontSize(9);

                // Tabla de productos
                col.Item().PaddingTop(14).Text("Asignación de Productos:").SemiBold();
                col.Item().PaddingTop(4).Table(tabla =>
                {
                    tabla.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(2.2f); // descripcion
                        c.RelativeColumn(0.9f); // codigo
                        c.RelativeColumn(1.3f); // plaga
                        c.RelativeColumn(1.2f); // lugar
                        c.RelativeColumn(0.7f); // area
                        c.RelativeColumn(0.8f); // concent
                        c.RelativeColumn(1.1f); // dosificacion
                        c.RelativeColumn(1.0f); // metodo
                        c.RelativeColumn(0.7f); // cantidad
                        c.RelativeColumn(0.7f); // unidad
                    });

                    static IContainer CeldaEnc(IContainer c) => c.Border(0.5f).BorderColor("#999999")
                        .Background("#F5F5F5").Padding(2).AlignMiddle();
                    static IContainer Celda(IContainer c) => c.Border(0.5f).BorderColor("#BBBBBB")
                        .Padding(2).AlignMiddle();

                    tabla.Header(h =>
                    {
                        h.Cell().Element(CeldaEnc).Text("Descripción").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Código").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Plaga a Tratar").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Lugar a Tratar").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Area\nm/m²/m³").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Concent.").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Dosificación").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Método\nAplicación").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Cantidad").FontSize(7).SemiBold();
                        h.Cell().Element(CeldaEnc).Text("Unidad\nMedida").FontSize(7).SemiBold();
                    });

                    foreach (var f in resultado.Filas)
                    {
                        tabla.Cell().Element(Celda).Text(DatoFila(f, "DESCRIP_ARTICULO")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).Text(DatoFila(f, "CODIGO_ARTICULO")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).Text(DatoFila(f, "NOMBRE_TIPOPLAGA")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).Text(DatoFila(f, "NOMBRE_LUGAR_TRATAR")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).AlignRight().Text(DatoFila(f, "AREA")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).AlignRight().Text(DatoFila(f, "CONCENTRACION")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).Text(DatoFila(f, "NOMBRE_DOSIFICACION")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).Text(DatoFila(f, "NOMBRE_METODO_APLICA")).FontSize(6.5f);
                        tabla.Cell().Element(Celda).AlignRight().Text(FormatoCantidad(f.TryGetValue("CANTIDAD", out var cant) ? cant : null)).FontSize(6.5f);
                        tabla.Cell().Element(Celda).Text(DatoFila(f, "UMEDIDA")).FontSize(6.5f);
                    }

                    if (resultado.Filas.Count == 0)
                    {
                        tabla.Cell().ColumnSpan(10).Element(Celda).AlignCenter()
                            .Text("Sin productos asignados.").FontSize(7).FontColor("#777777");
                    }
                });

                // Instrucciones
                col.Item().PaddingTop(18).Row(fila =>
                {
                    fila.ConstantItem(70).Text("Instrucciones :").SemiBold();
                    fila.RelativeItem().Text(instrucciones == "—" ? string.Empty : instrucciones);
                });

                // Firmas: usar las configurables (ERP/ParametroGeneral) para elaborado/entregado
                var firmas = resultado.Firmas.OrderBy(x => x.Orden).ToList();
                string NombreFirma(string fragmento) =>
                    firmas.FirstOrDefault(f => Normalizar(f.Cargo).Contains(fragmento, StringComparison.Ordinal))?.Nombre ?? string.Empty;

                col.Item().PaddingTop(60).Row(fila =>
                {
                    fila.RelativeItem().Column(c => FirmaBloque(c, "Elaborado Por:", NombreFirma("ELABORAD")));
                    fila.RelativeItem().Column(c => FirmaBloque(c, "Entregado Por:", NombreFirma("ENTREGAD")));
                    fila.RelativeItem().Column(c => FirmaBloque(c, "Firma del Cliente:", string.Empty));
                });
                col.Item().PaddingTop(28).Row(fila =>
                {
                    fila.RelativeItem().Column(c => FirmaBloque(c, "Firma Contabilidad:", string.Empty));
                    fila.RelativeItem().Column(c => FirmaBloque(c, "Nombre Firma Técnico:", string.Empty));
                    fila.RelativeItem();
                });
            });
        });
    }).GeneratePdf();

    private static void FirmaBloque(ColumnDescriptor col, string etiqueta, string nombre)
    {
        if (!string.IsNullOrWhiteSpace(nombre))
        {
            col.Item().PaddingBottom(2).AlignCenter().Text(nombre).FontSize(8);
        }
        col.Item().PaddingTop(string.IsNullOrWhiteSpace(nombre) ? 12 : 0).LineHorizontal(0.8f).LineColor("#444444");
        col.Item().PaddingTop(2).AlignCenter().Text(etiqueta).FontSize(8);
    }

    private static string Normalizar(string texto)
    {
        var descompuesto = texto.Normalize(System.Text.NormalizationForm.FormD);
        var limpio = new System.Text.StringBuilder(descompuesto.Length);
        foreach (var caracter in descompuesto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(caracter) != UnicodeCategory.NonSpacingMark)
            {
                limpio.Append(caracter);
            }
        }
        return limpio.ToString().Normalize(System.Text.NormalizationForm.FormC).ToUpperInvariant();
    }

    private static string FormatoCantidad(object? valor) => valor switch
    {
        null => "—",
        decimal n => n == decimal.Truncate(n) ? n.ToString("0", Cultura) : n.ToString("0.###", Cultura),
        double n => Math.Abs(n % 1) < 0.000001 ? n.ToString("0", Cultura) : n.ToString("0.###", Cultura),
        float n => Math.Abs(n % 1) < 0.000001 ? n.ToString("0", Cultura) : n.ToString("0.###", Cultura),
        _ => valor.ToString()?.Trim() is { Length: > 0 } t ? t : "—"
    };

    private static string Formato(object? valor) => valor switch
    {
        null => "—",
        DateTime fecha => fecha.ToString("dd/MM/yyyy", Cultura),
        DateOnly fecha => fecha.ToString("dd/MM/yyyy", Cultura),
        decimal numero => numero.ToString("N2", Cultura),
        double numero => numero.ToString("N2", Cultura),
        float numero => numero.ToString("N2", Cultura),
        bool booleano => booleano ? "SI" : "NO",
        _ => valor.ToString()?.Trim() switch
        {
            null => "—",
            { Length: 0 } => "—",
            var texto => texto
        }
    };
}
