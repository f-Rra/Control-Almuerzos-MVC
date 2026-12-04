using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SCA_MVC.Api;
using SCA_MVC.Data;
using SCA_MVC.Helpers;
using SCA_MVC.Models;
using SCA_MVC.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();

// Swagger: la documentación de la API de lectores, en /swagger
builder.Services.AddDocumentacionApi();

// Registrar DbContext con SQL Server
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection")));

// ── ASP.NET Identity ────────────────────────────────────────────────────────
// AddIdentity registra todos los servicios: UserManager, RoleManager,
// SignInManager, IPasswordHasher, IUserValidator, etc.
// Vincula ApplicationUser como entidad de usuario y IdentityRole como rol.
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    // Política de contraseñas
    options.Password.RequiredLength         = 6;
    options.Password.RequireDigit           = true;
    options.Password.RequireLowercase       = true;
    options.Password.RequireUppercase       = false;  // Relajado para facilidad de uso
    options.Password.RequireNonAlphanumeric = false;

    // Lockout: bloqueo tras intentos fallidos
    options.Lockout.DefaultLockoutTimeSpan  = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers      = true;

    // Usuario: email único, no requerir confirmación para simplificar
    options.User.RequireUniqueEmail         = true;
    options.SignIn.RequireConfirmedAccount  = false;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders()
.AddErrorDescriber<SpanishIdentityErrorDescriber>();

builder.Services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, AppUserClaimsPrincipalFactory>();

// La sesión se renueva con el uso, así que en cada pedido se revisa que el sello de seguridad
// del usuario siga siendo el mismo (por defecto Identity lo revisa cada 30 minutos). El sello
// cambia cuando se lo desactiva o se le cambia la contraseña: quien ya estaba adentro queda
// afuera en el pedido siguiente.
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    options.ValidationInterval = TimeSpan.Zero);

// Segundo esquema de autenticación, para los lectores RFID que llaman a la API con su clave.
// Se suma sin cambiar el esquema por defecto: las pantallas siguen usando la cookie de Identity.
builder.Services.AddAuthentication()
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, SCA_MVC.Api.ApiKeyAuthenticationHandler>(
        SCA_MVC.Api.ApiKeyAuthenticationHandler.Esquema, null);

// Cookie de autenticación: redirige a /Account/Login si no está autenticado
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath        = "/Account/Login";
    options.LogoutPath       = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan   = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});

builder.Services.AddScoped<IEmpresaNegocio, EmpresaNegocio>();
builder.Services.AddScoped<IEmpleadoNegocio, EmpleadoNegocio>();
builder.Services.AddScoped<IServicioNegocio, ServicioNegocio>();
builder.Services.AddScoped<IRegistroNegocio, RegistroNegocio>();
builder.Services.AddScoped<ILugarNegocio, LugarNegocio>();
builder.Services.AddScoped<ILectorNegocio, LectorNegocio>();
builder.Services.AddScoped<IReporteNegocio, ReporteNegocio>();
builder.Services.AddScoped<IEstadisticasNegocio, EstadisticasNegocio>();
builder.Services.AddScoped<IEmailService, EmailService>();

// Tope de pedidos por minuto para cada lector de la API (ver LimiteDeLaApi)
builder.Services.AddRateLimiter(LimiteDeLaApi.Configurar);

// El reloj de la aplicación: siempre da la hora de Argentina, esté donde esté el servidor
builder.Services.AddSingleton<TimeProvider, RelojArgentina>();

// Configuración de QuestPDF para uso comunitario
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var app = builder.Build();

// ── Seeding de roles y usuario admin por defecto ─────────────────────────────
// Se ejecuta al arrancar la aplicación. Si los roles o el admin ya existen,
// no se vuelven a crear (operación idempotente).
using (var scope = app.Services.CreateScope())
{
    // En un contenedor nuevo (docker compose) la base todavía no existe. Con esta opción la
    // aplicación aplica las migraciones al arrancar. Está apagada por defecto: en un servidor real
    // la base se actualiza a propósito, con `dotnet ef database update`.
    if (app.Configuration.GetValue<bool>("Database:MigrarAlArrancar"))
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();

    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    // Crear roles si no existen
    string[] roles = ["Admin", "Usuario"];
    foreach (var rol in roles)
    {
        if (!await roleManager.RoleExistsAsync(rol))
            await roleManager.CreateAsync(new IdentityRole(rol));
    }

    // Crear usuario administrador por defecto si no existe
    var adminConfig    = app.Configuration.GetSection("DefaultAdmin");
    var adminEmail     = adminConfig["Email"] ?? "admin@sca.com";
    var adminPassword  = adminConfig["Password"];

    if (await userManager.FindByEmailAsync(adminEmail) is null)
    {
        // Sin clave configurada no se crea el admin: la clave no puede estar escrita
        // en el codigo. Si el admin ya existe (como en Azure) esto no se pide.
        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            // los secretos de usuario solo se cargan en Development, asi que fuera de ahi
            // mandar a user-secrets seria mandar a un lugar que no se lee
            throw new InvalidOperationException(app.Environment.IsDevelopment()
                ? "Falta la clave del administrador. Corré esto en la carpeta SCA-MVC: " +
                  "dotnet user-secrets set \"DefaultAdmin:Password\" \"la-clave-que-quieras-para-el-admin\""
                : "Falta la clave del administrador. Definí la variable de entorno " +
                  "DefaultAdmin__Password con la clave del primer admin.");
        }

        var adminUser = new ApplicationUser
        {
            UserName       = adminEmail,
            Email          = adminEmail,
            NombreUsuario  = "Administrador",
            EmailConfirmed = true
        };

        var resultado = await userManager.CreateAsync(adminUser, adminPassword);
        if (!resultado.Succeeded)
            throw new InvalidOperationException("No se pudo crear el administrador: " +
                string.Join(" ", resultado.Errors.Select(e => e.Description)));

        await userManager.AddToRoleAsync(adminUser, "Admin");
    }
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

// Las respuestas de error sin contenido (404, 400…) se muestran con una página de la aplicación
// en vez de una hoja en blanco. Conserva el código de estado original.
app.UseStatusCodePagesWithReExecute("/Home/Estado/{0}");

app.UseHttpsRedirection();
app.UseRouting();

// La documentación de la API, antes de la autenticación: se puede leer sin iniciar sesión
app.UseDocumentacionApi();

// UseAuthentication debe ir ANTES de UseAuthorization
app.UseAuthentication();
app.UseAuthorization();

// Después de la autorización: el límite es por lector, y el lector se identifica ahí
app.UseRateLimiter();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

// Los tests de integración levantan la aplicación entera con WebApplicationFactory<Program>,
// que necesita ver esta clase. Con top-level statements el compilador la genera interna.
public partial class Program { }
