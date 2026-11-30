namespace Orkin.Cotizador.Api.DTOs;

/// <summary>Respuesta de una unidad de medida.</summary>
public sealed record UnidadMedidaResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string Abreviatura,
    bool PermiteDecimales,
    int Orden,
    bool EsActivo);

/// <summary>Solicitud para crear una unidad de medida.</summary>
public sealed record CrearUnidadMedidaRequest(
    string Codigo,
    string Nombre,
    string Abreviatura,
    bool PermiteDecimales,
    int Orden);

/// <summary>Solicitud para actualizar una unidad de medida.</summary>
public sealed record ActualizarUnidadMedidaRequest(
    string Nombre,
    string Abreviatura,
    bool PermiteDecimales,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de un técnico del catálogo compartido.</summary>
public sealed record TecnicoResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string? Telefono,
    string? Correo,
    string? Cargo,
    int Orden,
    bool EsActivo,
    string? ColorCalendario = null);

/// <summary>Solicitud para crear un técnico manual.</summary>
public sealed record CrearTecnicoRequest(
    string Codigo,
    string Nombre,
    string? Telefono,
    string? Correo,
    string? Cargo,
    int Orden,
    string? ColorCalendario = null);

/// <summary>Solicitud para actualizar un técnico.</summary>
public sealed record ActualizarTecnicoRequest(
    string Nombre,
    string? Telefono,
    string? Correo,
    string? Cargo,
    int Orden,
    bool EsActivo,
    string? ColorCalendario = null);

/// <summary>Respuesta de una categoría de producto.</summary>
public sealed record CategoriaProductoResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string? Descripcion,
    int Orden,
    bool EsActivo);

public sealed record CrearCategoriaProductoRequest(
    string Codigo,
    string Nombre,
    string? Descripcion,
    int Orden);

public sealed record ActualizarCategoriaProductoRequest(
    string Nombre,
    string? Descripcion,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de un tipo de servicio.</summary>
public sealed record TipoServicioResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string? Descripcion,
    Guid? UnidadMedidaId,
    string? UnidadMedidaNombre,
    bool EsResidencialPorDefecto,
    bool EsEmpresarialPorDefecto,
    int Orden,
    bool EsActivo);

public sealed record CrearTipoServicioRequest(
    string Codigo,
    string Nombre,
    string? Descripcion,
    Guid? UnidadMedidaId,
    bool EsResidencialPorDefecto,
    bool EsEmpresarialPorDefecto,
    int Orden);

public sealed record ActualizarTipoServicioRequest(
    string Nombre,
    string? Descripcion,
    Guid? UnidadMedidaId,
    bool EsResidencialPorDefecto,
    bool EsEmpresarialPorDefecto,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de un producto.</summary>
public sealed record ProductoResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string? Descripcion,
    Guid? CategoriaId,
    string? CategoriaNombre,
    Guid UnidadMedidaId,
    string UnidadMedidaNombre,
    string UnidadMedidaAbreviatura,
    decimal CostoActual,
    decimal PrecioVentaActual,
    int? VidaUtilMeses,
    bool EsActivo);

public sealed record CrearProductoRequest(
    string Codigo,
    string Nombre,
    string? Descripcion,
    Guid? CategoriaId,
    Guid UnidadMedidaId,
    decimal CostoActual,
    decimal PrecioVentaActual,
    int? VidaUtilMeses);

public sealed record ActualizarProductoRequest(
    string Nombre,
    string? Descripcion,
    Guid? CategoriaId,
    Guid UnidadMedidaId,
    decimal CostoActual,
    decimal PrecioVentaActual,
    int? VidaUtilMeses,
    bool EsActivo);

/// <summary>Respuesta de un cliente.</summary>
public sealed record ClienteResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string? RazonSocial,
    byte TipoClienteId,
    string TipoClienteNombre,
    string? CedulaORuc,
    string? IdentificacionFiscal,
    string? Direccion,
    string? Ciudad,
    string? Departamento,
    string? Telefono,
    string? Correo,
    string? ContactoNombre,
    string? ContactoCargo,
    string? SitioWeb,
    string? Notas,
    bool EsActivo);

public sealed record TipoClienteOption(
    byte Id,
    string Codigo,
    string Nombre);

public sealed record CrearClienteRequest(
    string Codigo,
    string Nombre,
    string? RazonSocial,
    byte TipoClienteId,
    string? CedulaORuc,
    string? IdentificacionFiscal,
    string? Direccion,
    string? Ciudad,
    string? Departamento,
    string? Telefono,
    string? Correo,
    string? ContactoNombre,
    string? ContactoCargo,
    string? SitioWeb,
    string? Notas);

public sealed record ActualizarClienteRequest(
    string Nombre,
    string? RazonSocial,
    byte TipoClienteId,
    string? CedulaORuc,
    string? IdentificacionFiscal,
    string? Direccion,
    string? Ciudad,
    string? Departamento,
    string? Telefono,
    string? Correo,
    string? ContactoNombre,
    string? ContactoCargo,
    string? SitioWeb,
    string? Notas,
    bool EsActivo);

/// <summary>Respuesta de un tipo de cambio.</summary>
public sealed record TipoCambioResponse(
    Guid Id,
    DateOnly Fecha,
    decimal Valor,
    byte FuenteId,
    string FuenteNombre,
    bool EsActivo);

public sealed record FuenteTipoCambioOption(
    byte Id,
    string Codigo,
    string Nombre);

/// <summary>Fila de la vista Softland, leída sin escribir en el ERP.</summary>
public sealed record TipoCambioSoftlandResponse(
    string CodigoTipoCambio,
    string? DescripcionTipoCambio,
    DateOnly Fecha,
    decimal Valor,
    string? CodigoExterno,
    string? UsuarioSoftland,
    string? RowPointerSoftland);

/// <summary>Conteo devuelto por el SP de sincronización.</summary>
public sealed record SincronizacionTipoCambioResponse(
    int Insertados,
    int Actualizados,
    int Omitidos,
    DateOnly? UltimaFecha,
    decimal? UltimoValor);

/// <summary>Respuesta de una frecuencia de servicio.</summary>
public sealed record FrecuenciaResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    int? NumeroServicios,
    bool Activo,
    int Orden,
    bool EsActivo);

public sealed record CrearFrecuenciaRequest(
    string Codigo,
    string Nombre,
    int? NumeroServicios,
    bool Activo,
    int Orden);

public sealed record ActualizarFrecuenciaRequest(
    string Nombre,
    int? NumeroServicios,
    bool Activo,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de una locación de cliente.</summary>
public sealed record LocacionResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string? ClienteCodigo,
    string? Departamento,
    string? Municipio,
    string? ZonaBarrio,
    string? Contacto1,
    string? Contacto2,
    string? Contacto3,
    string? Telefono,
    string? TelefonoConvencional,
    string? Correo1,
    string? Correo2,
    string? Correo3,
    decimal? Distancia,
    decimal? Latitud,
    decimal? Longitud,
    bool Activo,
    bool Notificar,
    int Orden,
    bool EsActivo);

public sealed record CrearLocacionRequest(
    string Codigo,
    string Nombre,
    string? ClienteCodigo,
    string? Departamento,
    string? Municipio,
    string? ZonaBarrio,
    string? Contacto1,
    string? Contacto2,
    string? Contacto3,
    string? Telefono,
    string? TelefonoConvencional,
    string? Correo1,
    string? Correo2,
    string? Correo3,
    decimal? Distancia,
    decimal? Latitud,
    decimal? Longitud,
    bool Activo,
    bool Notificar,
    int Orden);

public sealed record ActualizarLocacionRequest(
    string Nombre,
    string? ClienteCodigo,
    string? Departamento,
    string? Municipio,
    string? ZonaBarrio,
    string? Contacto1,
    string? Contacto2,
    string? Contacto3,
    string? Telefono,
    string? TelefonoConvencional,
    string? Correo1,
    string? Correo2,
    string? Correo3,
    decimal? Distancia,
    decimal? Latitud,
    decimal? Longitud,
    bool Activo,
    bool Notificar,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de un método de aplicación.</summary>
public sealed record MetodoAplicacionResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    bool Activo,
    int Orden,
    bool EsActivo);

public sealed record CrearMetodoAplicacionRequest(
    string Codigo,
    string Nombre,
    bool Activo,
    int Orden);

public sealed record ActualizarMetodoAplicacionRequest(
    string Nombre,
    bool Activo,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de un tipo de plaga.</summary>
public sealed record TipoPlagaResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    bool Activo,
    int Orden,
    bool EsActivo);

public sealed record CrearTipoPlagaRequest(
    string Codigo,
    string Nombre,
    bool Activo,
    int Orden);

public sealed record ActualizarTipoPlagaRequest(
    string Nombre,
    bool Activo,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de un tipo de ubicación.</summary>
public sealed record TipoUbicacionResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    bool Activo,
    int Orden,
    bool EsActivo);

public sealed record CrearTipoUbicacionRequest(
    string Codigo,
    string Nombre,
    bool Activo,
    int Orden);

public sealed record ActualizarTipoUbicacionRequest(
    string Nombre,
    bool Activo,
    int Orden,
    bool EsActivo);

/// <summary>Respuesta de un vehículo.</summary>
public sealed record VehiculoResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    string? Placa,
    string? Circulacion,
    string? TipoVehiculo,
    decimal? Eficiencia,
    bool Gps,
    DateOnly? FechaGps,
    bool Activo,
    int Orden,
    bool EsActivo);

public sealed record CrearVehiculoRequest(
    string Codigo,
    string Nombre,
    string? Placa,
    string? Circulacion,
    string? TipoVehiculo,
    decimal? Eficiencia,
    bool Gps,
    DateOnly? FechaGps,
    bool Activo,
    int Orden);

public sealed record ActualizarVehiculoRequest(
    string Nombre,
    string? Placa,
    string? Circulacion,
    string? TipoVehiculo,
    decimal? Eficiencia,
    bool Gps,
    DateOnly? FechaGps,
    bool Activo,
    int Orden,
    bool EsActivo);

/// <summary>
/// Opción legible leída directamente de una vista <c>vv*</c> del ERP (D-20). El valor que se
/// guarda sigue siendo <see cref="Codigo"/>; <see cref="Descripcion"/> solo se muestra en la UI.
/// <see cref="Detalle"/> es información extra del ERP (placa del vehículo, cliente de la locación,
/// iniciales del técnico o actividad del tipo de servicio); <see cref="UnidadMedida"/> es la unidad
/// de venta del artículo o de la dosificación; <see cref="Clasificacion"/> es el
/// <c>CAT_CLIENTE</c> del cliente o la <c>CLASIFICACION</c> del artículo; <see cref="Costo"/> es el
/// <c>COSTO_UNITARIO</c> del artículo. Los cinco campos restantes solo se llenan para locaciones
/// (<c>vvLocacionesClientes</c>): contactos, teléfono, correos, zona/departamento/municipio y
/// coordenadas válidas. Ningún campo es dato propio del cotizador.
/// </summary>
public sealed record OpcionErpResponse(
    string Codigo,
    string Descripcion,
    string? Detalle = null,
    string? UnidadMedida = null,
    string? Clasificacion = null,
    decimal? Costo = null,
    string? Contactos = null,
    string? Telefono = null,
    string? Correo = null,
    string? Ubicacion = null,
    string? Coordenadas = null);

/// <summary>Un único contrato para todas las opciones ERP que antes se capturaban como texto.</summary>
public sealed record OpcionesErpResponse(
    IReadOnlyList<OpcionErpResponse> Locaciones,
    IReadOnlyList<OpcionErpResponse> Vehiculos,
    IReadOnlyList<OpcionErpResponse> Plagas,
    IReadOnlyList<OpcionErpResponse> Ubicaciones,
    IReadOnlyList<OpcionErpResponse> Dosificaciones,
    IReadOnlyList<OpcionErpResponse> Metodos,
    IReadOnlyList<OpcionErpResponse> Frecuencias,
    IReadOnlyList<OpcionErpResponse> Equipos,
    IReadOnlyList<OpcionErpResponse> Bodegas,
    IReadOnlyList<OpcionErpResponse> Clientes,
    IReadOnlyList<OpcionErpResponse> TiposServicio,
    IReadOnlyList<OpcionErpResponse> Tecnicos,
    IReadOnlyList<OpcionErpResponse> Articulos,
    IReadOnlyList<OpcionErpResponse> ActivosAmortizables,
    IReadOnlyList<OpcionErpResponse> Unidades,
    IReadOnlyList<OpcionErpResponse> Clasificaciones);
