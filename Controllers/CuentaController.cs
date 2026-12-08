using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecretParty.Data;
using SecretParty.Models;
using SecretParty.Servicios;

namespace SecretParty.Controllers
{
    public class CuentaController : Controller
    {
        private readonly AppDbContext _db;
        private readonly PasswordHasher<Usuario> _hasher = new();
        private readonly IRastreador _rastreador;
        private readonly IAvisos _avisos;

        public CuentaController(AppDbContext db, IRastreador rastreador, IAvisos avisos)
        {
            _db = db;
            _rastreador = rastreador;
            _avisos = avisos;
        }

        // ---------- REGISTRO ----------
        [HttpGet]
        public IActionResult Registro() => View();

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Registro(RegistroViewModel model)
        {
            // Trim() borra los espacios del principio y del final que se escriben sin querer:
            // "epix " se guarda como "epix". Los espacios del medio ("chloe moss") se quedan.
            // (La contraseña NO se toca: ahí un espacio puede ser parte de la clave a propósito.)
            model.NombreUsuario = model.NombreUsuario?.Trim() ?? "";
            model.Email = model.Email?.Trim() ?? "";

            // VALIDACIÓN EN EL BACK-END del dato sensible: solo mayores de 18
            var errorEdad = Edad.Validar(model.FechaNacimiento);
            if (errorEdad != null)
                ModelState.AddModelError(nameof(model.FechaNacimiento), errorEdad);

            if (!ModelState.IsValid) return View(model);

            if (await _db.Usuarios.AnyAsync(u => u.Email == model.Email))
            {
                ModelState.AddModelError(nameof(model.Email), "Ya existe una cuenta con este email");
                return View(model);
            }
            if (await _db.Usuarios.AnyAsync(u => u.NombreUsuario == model.NombreUsuario))
            {
                ModelState.AddModelError(nameof(model.NombreUsuario), "Ese nombre de usuario ya está ocupado");
                return View(model);
            }

            var usuario = new Usuario
            {
                NombreUsuario = model.NombreUsuario,
                Email = model.Email,
                FechaNacimiento = model.FechaNacimiento
            };
            // esta es la encriptacion de la clave del usuario 
            usuario.PasswordHash = _hasher.HashPassword(usuario, model.Password);

            _db.Usuarios.Add(usuario);
            await _db.SaveChangesAsync();

            // Correo de bienvenida. Solo se deja en la cola: el registro no espera a Gmail.
            // Si el correo no existe, Gmail lo rebota después y la app ni se entera (no da error).
            _avisos.Bienvenida(usuario);

            await IniciarSesion(usuario);
            // recien se registro y le lleva a crear su nueva cuenta 
            return RedirectToAction("Editar", "Perfil");
        }

        // ---------- LOGIN ----------
        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid) return View(model);

            // Si al copiar y pegar el correo se coló un espacio, igual te deja entrar
            model.Email = model.Email.Trim();
            var usuario = await _db.Usuarios.FirstOrDefaultAsync(u => u.Email == model.Email);

            if (usuario == null ||
                _hasher.VerifyHashedPassword(usuario, usuario.PasswordHash, model.Password)
                    == PasswordVerificationResult.Failed)
            {
                // TRAZA: el login falló
                await _rastreador.RegistrarAsync("Login", "Autenticacion", ResultadoTraza.Falla,
                    "Email o contraseña incorrectos");
                ModelState.AddModelError(string.Empty, "Email o contraseña incorrectos");
                return View(model);
            }

            await IniciarSesion(usuario);
            // TRAZA: el login funcionó
            await _rastreador.RegistrarAsync("Login", "Autenticacion", ResultadoTraza.Exito);

            // este es el que redirige 
            if (!string.IsNullOrEmpty(model.ReturnUrl) && Url.IsLocalUrl(model.ReturnUrl))
                return Redirect(model.ReturnUrl);

            // El admin va a su dashboard; los demás, a su perfil
            if (usuario.EsAdmin)
                return RedirectToAction("Index", "Admin");

            return RedirectToAction("Index", "Perfil");
        }

        // ---------- LOGOUT ----------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login");
        }

        // ---------- ACCESO DENEGADO ----------
        // Tiene sesión pero no el rol necesario (ej: un usuario normal entrando a /Admin)
        [HttpGet]
        public IActionResult AccesoDenegado() => View();

        // hace la "credencial" (cookie) del usuario logueado
        private async Task IniciarSesion(Usuario usuario)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
                new Claim(ClaimTypes.Name, usuario.NombreUsuario),
                new Claim(ClaimTypes.Email, usuario.Email)
            };
            // Si es admin, la credencial lleva el rol "Admin"
            if (usuario.EsAdmin)
                claims.Add(new Claim(ClaimTypes.Role, "Admin"));

            var identidad = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identidad));
        }
    }
}