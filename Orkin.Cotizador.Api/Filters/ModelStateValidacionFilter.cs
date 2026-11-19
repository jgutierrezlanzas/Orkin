using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Orkin.Cotizador.Api.Extensions;
using Orkin.Cotizador.Core.Domain.Comun;

namespace Orkin.Cotizador.Api.Filters;

/// <summary>
/// Convierte un cuerpo mal enlazado en un <c>400</c> con el sobre de la API, en vez de dejar que la
/// acción reciba parámetros nulos y reviente con un <see cref="NullReferenceException"/> dentro del
/// controlador.
/// <para><b>Por qué hace falta:</b> el filtro automático de <c>ModelState</c> se apagó para que todos
/// los errores salieran en forma de <c>ApiResponse</c>. Apagarlo sin reemplazarlo deja un hueco: un
/// campo con el tipo equivocado —un <c>"SI"</c> donde la API espera un <c>bool</c>, por ejemplo—
/// no se enlaza, la validación automática ya no corta, y la acción se ejecuta con el DTO en nulo. El
/// resultado es un <c>500</c> genérico que la pantalla muestra como "error inesperado", sin decir
/// qué campo hay que corregir.</para>
/// <para>Este filtro cierra ese hueco usando el mismo sobre y el mismo código HTTP que ya usa el
/// middleware de excepciones: <c>VALIDACION</c> sale como <c>400</c> y trae los campos en
/// <c>Errores</c>.</para>
/// </summary>
public sealed class ModelStateValidacionFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext contexto)
    {
        if (contexto.ModelState.IsValid)
        {
            return;
        }

        var errores = contexto.ModelState
            .Where(entrada => entrada.Value?.Errors.Count > 0)
            .Select(entrada => new ApiResponse<Unit>.ErrorCampo(
                entrada.Key,
                Mensaje(entrada.Value!.Errors)))
            .ToList();

        var respuesta = ApiResponse<Unit>.Validacion(errores);
        contexto.Result = new JsonResult(respuesta)
        {
            StatusCode = respuesta.CodigoHttp()
        };
    }

    public void OnActionExecuted(ActionExecutedContext contexto)
    {
    }

    /// <summary>
    /// Los errores de conversión de JSON no siempre traen texto: el mensaje de la excepción es
    /// técnico y no debe filtrarse. Si no hay nada presentable, se dice qué pasó sin detalle.
    /// </summary>
    private static string Mensaje(IEnumerable<Microsoft.AspNetCore.Mvc.ModelBinding.ModelError> errores)
    {
        var textos = errores
            .Select(error => error.ErrorMessage.Trim())
            .Where(texto => texto.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return textos.Count == 0
            ? "El valor de este campo no tiene el formato esperado."
            : string.Join(" ", textos);
    }
}
