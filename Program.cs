using Microsoft.EntityFrameworkCore;
using SecretParty.Data;
using Microsoft.AspNetCore.Authentication.Cookies;
using SecretParty.Servicios;

var builder = WebApplication.CreateBuilder(args);

// Datos secretos (la clave del correo). Este archivo está en .gitignore: nunca llega a GitHub.
// optional: true = si no existe (ej. en la compu de alguien que clonó el repo), la app arranca igual.
builder.Configuration.AddJsonFile("appsettings.Secretos.json", optional: true, reloadOnChange: true);

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddDbContext<AppDbContext>(options =>
options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// Nuestro servicio para guardar/borrar fotos. "Scoped" = uno nuevo por cada petición.
// Los controladores lo reciben en su constructor (inyección de dependencias), igual que AppDbContext.
builder.Services.AddScoped<IAlmacenFotos, AlmacenFotos>();

// Trazas (paper de patrones de diseño): anota qué pasó en cada petición
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IRastreador, Rastreador>();

// Inyector de fallas. "Singleton" = UNO solo para toda la app,
// así lo que el admin configura vale para todas las peticiones.
// (Vive en memoria: al reiniciar la app, el modo caos arranca apagado.)
builder.Services.AddSingleton<ICaos, Caos>();

// Retry + Fallback (patrones del paper), con trazas de cada intento
builder.Services.AddScoped<IResiliencia, Resiliencia>();

// Buscador de canciones (API de iTunes). AddHttpClient nos da un HttpClient bien manejado
// (reusa conexiones). Timeout corto: si Apple tarda más de 5 s, cuenta como falla y se reintenta.
builder.Services.AddHttpClient<IBuscadorCanciones, BuscadorCanciones>(c => c.Timeout = TimeSpan.FromSeconds(5));

// CACHÉ en memoria (patrón Caching del paper): guarda las búsquedas de canciones 30 minutos.
// SizeLimit = máximo 500 búsquedas guardadas; así la memoria del servidor no crece sin control.
builder.Services.AddMemoryCache(o => o.SizeLimit = 500);

// CORREOS: la cola es Singleton (una sola para toda la app). Los controladores dejan ahí los correos
// y dos trabajadores en segundo plano (AddHostedService) los mandan y revisan los recordatorios.
builder.Services.AddSingleton<ColaCorreos>();
builder.Services.AddScoped<IAvisos, Avisos>();

// FACTORY de correos: le pides un TipoAviso y te entrega la plantilla que lo arma.
// Registramos SOLAS todas las clases que cumplen IPlantillaAviso (las de Servicios/Avisos/Plantillas):
// para agregar un correo nuevo basta con crear su clase; no hay que tocar esta lista (Open/Closed).
builder.Services.AddSingleton<IFabricaAvisos, FabricaAvisos>();
foreach (var plantilla in typeof(IPlantillaAviso).Assembly.GetTypes()
             .Where(t => typeof(IPlantillaAviso).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract))
    builder.Services.AddSingleton(typeof(IPlantillaAviso), plantilla);
builder.Services.AddHostedService<EnviadorCorreos>();
builder.Services.AddHostedService<RecordatorioHangs>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Cuenta/Login";        // a dónde te manda si no estás logueada
        options.LogoutPath = "/Cuenta/Logout";
        options.AccessDeniedPath = "/Cuenta/AccesoDenegado"; // logueada pero sin permiso (no es admin)
        options.ExpireTimeSpan = TimeSpan.FromHours(2);
    });
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();

    // La cuenta con el email de "Admin:Email" (appsettings.json) se vuelve admin al arrancar
    var adminEmail = builder.Configuration["Admin:Email"];
    if (!string.IsNullOrWhiteSpace(adminEmail))
    {
        var admin = db.Usuarios.FirstOrDefault(u => u.Email == adminEmail);
        if (admin != null && !admin.EsAdmin)
        {
            admin.EsAdmin = true;
            db.SaveChanges();
        }
    }
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

// MapStaticAssets (abajo) solo conoce los archivos que existían al COMPILAR la app.
// Las fotos que suben los usuarios aparecen después, así que UseStaticFiles las sirve
// leyendo wwwroot en el momento (ej: /uploads/perfiles/abc.jpg).
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
