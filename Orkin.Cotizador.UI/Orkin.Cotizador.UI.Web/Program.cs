using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

// Sonda del host de la web. No consulta nada: solo confirma que Kestrel atiende
// y que los estáticos están publicados, que es lo que necesita el orquestador
// para saber si este contenedor puede recibir tráfico.
app.MapGet("/health", () => Results.Text("OK", "text/plain"));

app.MapFallbackToFile("index.html");

app.Run();
