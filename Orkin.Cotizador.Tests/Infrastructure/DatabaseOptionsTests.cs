using Orkin.Cotizador.Core.Infrastructure.Options;

namespace Orkin.Cotizador.Tests.Infrastructure;

/// <summary>
/// La guarda contra la BD del ERP compara el nombre exacto: cada entorno nombra su BD de
/// plataforma como quiera y un prefijo «SINCOERPORKIN» no debe confundirse con la del ERP.
/// </summary>
public sealed class DatabaseOptionsTests
{
    [Theory]
    [InlineData("Server=sql;Database=SINCOERPORKIN;User Id=u;Password=p;Encrypt=False")]
    [InlineData("Data Source=sql;Initial Catalog=sincoerporkin;User Id=u;Password=p;Encrypt=False")]
    public void ApuntaAlErp_ConElNombreExactoDelErp_True(string cadena)
    {
        Assert.True(new DatabaseOptions { ConnectionString = cadena }.ApuntaAlErp);
    }

    [Theory]
    [InlineData("Server=10.40.50.1;Database=SINCOERPORKIN_STAGING;User Id=u;Password=p;Encrypt=False")]
    [InlineData("Server=10.40.50.1;Database=ORKIN_PROD;User Id=u;Password=p;Encrypt=False")]
    public void ApuntaAlErp_ConOtroNombreEnElMismoServidor_False(string cadena)
    {
        Assert.False(new DatabaseOptions { ConnectionString = cadena }.ApuntaAlErp);
    }

    [Fact]
    public void ApuntaAlErp_SinCadena_False()
    {
        Assert.False(new DatabaseOptions().ApuntaAlErp);
    }
}
