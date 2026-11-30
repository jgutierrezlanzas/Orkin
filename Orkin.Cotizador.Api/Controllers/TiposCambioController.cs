using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orkin.Cotizador.Api.DTOs;
using Orkin.Cotizador.Api.Extensions;
using Orkin.Cotizador.Core.Application.Catalogos;
using Orkin.Cotizador.Core.Domain.Catalogos;
using Orkin.Cotizador.Core.Domain.Comun;
using Orkin.Cotizador.Core.Infrastructure.Persistence;

namespace Orkin.Cotizador.Api.Controllers;

[ApiController]
[Route("api/catalogos/tipos-cambio")]
[Produces("application/json")]
[Authorize("CATALOGOS.VER")]
public sealed class TiposCambioController : ControllerBase
{
    private readonly TipoCambioService _servicio;
    private readonly CotizadorDbContext _contexto;

    public TiposCambioController(TipoCambioService servicio, CotizadorDbContext contexto)
    {
        _servicio = servicio;
        _contexto = contexto;
    }

    [HttpGet]
    public async Task<IResult> Listar(CancellationToken cancellationToken)
    {
        var entidades = await _servicio.ListarAsync(cancellationToken: cancellationToken);
        var dtos = entidades.Select(AResponse).ToList();
        return ApiResponse<IReadOnlyList<TipoCambioResponse>>.Ok(dtos).AHttp();
    }

    /// <summary>
    /// Histórico de Softland leído de la vista. Es solo lectura: nada de aquí escribe en FUMIPLAGA.
    /// </summary>
    [HttpGet("softland")]
    public async Task<IResult> Softland(CancellationToken cancellationToken)
    {
        var datos = await _servicio.ListarSoftlandAsync(cancellationToken);
        var dtos = datos.Select(d => new TipoCambioSoftlandResponse(
            d.CodigoTipoCambio, d.DescripcionTipoCambio, d.Fecha, d.Valor,
            d.CodigoExterno, d.UsuarioSoftland, d.RowPointerSoftland)).ToList();

        return ApiResponse<IReadOnlyList<TipoCambioSoftlandResponse>>.Ok(dtos).AHttp();
    }

    [HttpGet("fuentes")]
    public async Task<IResult> Fuentes(CancellationToken cancellationToken)
    {
        var fuentes = await _contexto.FuenteTipoCambioCatalogo
            .AsNoTracking()
            .Where(f => f.EsActivo)
            .OrderBy(f => f.Orden)
            .Select(f => new FuenteTipoCambioOption(f.Id, f.Codigo, f.Nombre))
            .ToListAsync(cancellationToken);

        return ApiResponse<IReadOnlyList<FuenteTipoCambioOption>>.Ok(fuentes).AHttp();
    }

    [HttpGet("vigente")]
    public async Task<IResult> Vigente(
        [FromQuery] DateOnly? fecha,
        CancellationToken cancellationToken)
    {
        // La interfaz siempre manda la fecha, pero si alguien llama sin ella no tiene sentido
        // buscar el 0001-01-01: lo que quiere saber es el tipo de cambio de hoy.
        var fechaConsulta = fecha ?? DateOnly.FromDateTime(DateTime.Today);
        var entidad = await _servicio.ObtenerVigenteAsync(fechaConsulta, cancellationToken);

        if (entidad is null)
        {
            return ApiResponse<TipoCambioResponse>
                .Error("TIPO_CAMBIO_NO_ENCONTRADO", $"No hay tipo de cambio vigente para {fechaConsulta:yyyy-MM-dd}.")
                .AHttp();
        }

        return ApiResponse<TipoCambioResponse>.Ok(AResponse(entidad)).AHttp();
    }

    [HttpGet("{id:guid}")]
    public async Task<IResult> Obtener(Guid id, CancellationToken cancellationToken)
    {
        var entidad = await _servicio.ObtenerPorIdAsync(id, cancellationToken);

        if (entidad is null)
        {
            return ApiResponse<TipoCambioResponse>
                .Error("TIPO_CAMBIO_NO_ENCONTRADO", "El tipo de cambio no existe.")
                .AHttp();
        }

        return ApiResponse<TipoCambioResponse>.Ok(AResponse(entidad)).AHttp();
    }

    /// <summary>
    /// Materializa en la base de plataforma los tipos de cambio de Softland. No hay alta manual:
    /// la única forma de cargar la tasa es este SP.
    /// </summary>
    [HttpPost("sincronizar")]
    [Authorize("CATALOGOS.EDITAR")]
    public async Task<IResult> Sincronizar(
        [FromQuery] bool soloUltimo = true,
        [FromQuery] Guid? erpConexionId = null,
        CancellationToken cancellationToken = default)
    {
        var resultado = await _servicio.SincronizarAsync(soloUltimo, erpConexionId, cancellationToken);

        return ApiResponse<SincronizacionTipoCambioResponse>.Ok(new(
            resultado.Insertados,
            resultado.Actualizados,
            resultado.Omitidos,
            resultado.UltimaFecha,
            resultado.UltimoValor)).AHttp();
    }

    private static TipoCambioResponse AResponse(Orkin.Cotizador.Core.Domain.Entidades.TipoCambio t)
        => new(
            t.Id,
            t.Fecha,
            t.Valor,
            t.FuenteId,
            t.Fuente?.Nombre ?? string.Empty,
            t.IsActive);
}