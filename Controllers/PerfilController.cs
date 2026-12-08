using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using SecretParty.Data;
using SecretParty.Models;
using SecretParty.Servicios;

namespace SecretParty.Controllers
{
    [Authorize] //  este controlador exige haber iniciado sesión
    public class PerfilController : Controller
    {
        private readonly AppDbContext _db;
        private readonly IAlmacenFotos _fotos;
        private readonly IResiliencia _resiliencia;

        public PerfilController(AppDbContext db, IAlmacenFotos fotos, IResiliencia resiliencia)
        {
            _db = db;
            _fotos = fotos;
            _resiliencia = resiliencia;
        }
        // Se ejecuta ANTES de cualquier acción de este controlador.
        // El admin no tiene perfil social: si intenta entrar aquí, lo mandamos a su panel.
        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (User.IsInRole("Admin"))
                context.Result = RedirectToAction("Index", "Admin");
        }

        // ---------- VER MI PERFIL (Read) ----------
        // GET: /Perfil
        public async Task<IActionResult> Index()
        {
            var usuario = await ObtenerUsuarioActual();
            if (usuario == null) return RedirectToAction("Login", "Cuenta");

            // El numerito de "Ver solicitudes": gente esperando entrar a mis hangs
            var ahora = Fechas.Ahora;
            ViewBag.Pendientes = await _db.Solicitudes.CountAsync(s =>
                s.Evento!.AnfitrionId == usuario.Id && s.Estado == EstadoSolicitud.Pendiente
                && s.Evento.FechaHora >= ahora && s.Evento.Estado == EstadoEvento.Activo);
            ViewBag.NoLeidos = await _db.Mensajes.CountAsync(m => m.DestinatarioId == usuario.Id && !m.Leido);

            return View(usuario);
        }

        // ---------- EDITAR MI PERFIL (Update) ----------
        // GET: /Perfil/Editar  -> muestra el formulario con mis datos actuales
        [HttpGet]
        public async Task<IActionResult> Editar()
        {
            var usuario = await ObtenerUsuarioActual();
            if (usuario == null) return RedirectToAction("Login", "Cuenta");

            var model = new EditarPerfilViewModel
            {
                NombreUsuario = usuario.NombreUsuario,
                Descripcion = usuario.Descripcion,
                FechaNacimiento = usuario.FechaNacimiento,
                Intereses = Hobbies.Separar(usuario.Intereses),
                Instagram = usuario.Instagram,
                FotoActual = usuario.FotoPerfil
            };
            ViewBag.HobbiesAnteriores = model.Intereses;
            return View(model);
        }

        // POST: /Perfil/Editar  -> guarda los cambios
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Editar(EditarPerfilViewModel model)
        {
            var usuario = await ObtenerUsuarioActual();
            if (usuario == null) return RedirectToAction("Login", "Cuenta");

            // Sin espacios sobrantes al principio o al final ("epix " -> "epix")
            model.NombreUsuario = model.NombreUsuario?.Trim() ?? "";
            model.Descripcion = model.Descripcion?.Trim();
            model.Instagram = model.Instagram?.Trim();

            // VALIDACIÓN EN EL BACK-END: nadie puede cambiarse la fecha para quedar menor de 18
            var errorEdad = Edad.Validar(model.FechaNacimiento);
            if (errorEdad != null)
                ModelState.AddModelError(nameof(model.FechaNacimiento), errorEdad);

            // Si eligió una foto, revisamos que sea una imagen de verdad y no muy pesada
            if (model.Foto != null)
            {
                var errorFoto = _fotos.Validar(model.Foto);
                if (errorFoto != null)
                    ModelState.AddModelError(nameof(model.Foto), errorFoto);
            }

            if (model.Intereses.Count > Hobbies.Maximo)
                ModelState.AddModelError(nameof(model.Intereses), $"Elige máximo {Hobbies.Maximo} hobbies");

            // Si volvemos al formulario, que siga mostrando la foto que ya tenía
            model.FotoActual = usuario.FotoPerfil;
            ViewBag.HobbiesAnteriores = Hobbies.Separar(usuario.Intereses);

            if (!ModelState.IsValid) return View(model);

            // El nombre no puede estar ocupado por OTRA persona
            if (await _db.Usuarios.AnyAsync(u => u.NombreUsuario == model.NombreUsuario && u.Id != usuario.Id))
            {
                ModelState.AddModelError(nameof(model.NombreUsuario), "Ese nombre de usuario ya está ocupado");
                return View(model);
            }

            // Foto nueva: guardamos la nueva y borramos la vieja del disco
                       if (model.Foto != null)
            {
                var vieja = usuario.FotoPerfil;
                var archivo = model.Foto;

                // RETRY + FALLBACK: intenta guardar la foto hasta 3 veces;
                // si no se puede, plan B = quedarse con la foto que ya tenía
                var nueva = await _resiliencia.EjecutarAsync<string?>("GuardarFoto",
                    "AlmacenFotos", async () => await _fotos.Guardar(archivo, "perfiles"),
                    "FotoAnterior", () => Task.FromResult(vieja));

                if (nueva != vieja)
                {
                    usuario.FotoPerfil = nueva;
                    _fotos.Borrar(vieja);
                }
                else
                {
                    TempData["Mensaje"] = "No pudimos guardar tu foto nueva 😕 Dejamos la anterior, intenta otra vez más tarde.";
                }
            }
            else if (model.QuitarFoto)
            {
                _fotos.Borrar(usuario.FotoPerfil);
                usuario.FotoPerfil = null;
            }

            usuario.NombreUsuario = model.NombreUsuario;
            usuario.Descripcion = model.Descripcion;
            usuario.FechaNacimiento = model.FechaNacimiento;
            // Solo los del catálogo (o los que ya tenía escritos de antes)
            usuario.Intereses = Hobbies.Limpiar(model.Intereses, Hobbies.Separar(usuario.Intereses));
            usuario.Instagram = model.Instagram;
            await _db.SaveChangesAsync();

            // Renovamos la cookie para que el saludo de arriba muestre el nombre nuevo
            await RenovarCookie(usuario);

            return RedirectToAction(nameof(Index));
        }

        // ---------- ELIMINAR MI CUENTA (Delete) ----------
        // GET: /Perfil/Eliminar  -> pantalla de "¿Segura?"
        [HttpGet]
        public async Task<IActionResult> Eliminar()
        {
            var usuario = await ObtenerUsuarioActual();
            if (usuario == null) return RedirectToAction("Login", "Cuenta");
            return View(usuario);
        }

        // POST: /Perfil/Eliminar  -> borra la cuenta de verdad
        [HttpPost, ActionName("Eliminar")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EliminarConfirmado()
        {
            var usuario = await ObtenerUsuarioActual();
            if (usuario != null)
            {
                // Que las fotos no queden huérfanas en el disco (los eventos se borran solos por la cascada)
                foreach (var portada in await _db.Eventos.Where(e => e.AnfitrionId == usuario.Id).Select(e => e.FotoPortada).ToListAsync())
                    _fotos.Borrar(portada);
                _fotos.Borrar(usuario.FotoPerfil);
                _db.Usuarios.Remove(usuario);
                await _db.SaveChangesAsync();
            }

            // Sin cuenta ya no puede seguir con la sesión abierta
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Registro", "Cuenta");
        }

        // Busca en la base al usuario de la cookie (nunca uno que venga de la URL)
        private async Task<Usuario?> ObtenerUsuarioActual()
        {
            var id = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            return await _db.Usuarios.FindAsync(id);
        }

        private async Task RenovarCookie(Usuario usuario)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
                new Claim(ClaimTypes.Name, usuario.NombreUsuario),
                new Claim(ClaimTypes.Email, usuario.Email)
            };
            // Sin esto, al editar el perfil el admin perdería su rol
            if (usuario.EsAdmin)
                claims.Add(new Claim(ClaimTypes.Role, "Admin"));

            var identidad = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identidad));
        }
    }
}
