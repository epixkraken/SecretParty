using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SecretParty.Data;
using SecretParty.Models;
using SecretParty.Servicios;

namespace SecretParty.Controllers
{
    // Solo entra quien tiene sesión Y el rol "Admin".
    // Sin sesión -> al login. Con sesión pero sin rol -> Acceso denegado.
    [Authorize(Roles = "Admin")]
    public class AdminController : Controller
    {
        // Con esta cantidad de flags, el perfil sale marcado "en riesgo"
        public const int LimiteReportes = 3;

        private readonly AppDbContext _db;
        private readonly IAlmacenFotos _fotos;
        private readonly ICaos _caos;
        private readonly IRastreador _rastreador;

        public AdminController(AppDbContext db, IAlmacenFotos fotos, ICaos caos, IRastreador rastreador)
        {
            _db = db;
            _fotos = fotos;
            _caos = caos;
            _rastreador = rastreador;
        }
        // ---------- DASHBOARD ----------
        // GET: /Admin
        public async Task<IActionResult> Index()
        {
            var haceUnaSemana = DateTime.Now.AddDays(-7);

            var model = new PanelAdminViewModel
            {
                TotalUsuarios = await _db.Usuarios.CountAsync(),
                NuevosEstaSemana = await _db.Usuarios.CountAsync(u => u.FechaRegistro >= haceUnaSemana),
                TotalReportes = await _db.Reportes.CountAsync(),
                // Agrupa los reportes por usuario y cuenta cuántos pasan el límite
                UsuariosEnRiesgo = await _db.Reportes
                    .GroupBy(r => r.UsuarioReportadoId)
                    .CountAsync(g => g.Count() >= LimiteReportes),
                UltimosReportes = await _db.Reportes
                    .Include(r => r.UsuarioReportado)
                    .Include(r => r.Motivo).ThenInclude(m => m!.Categoria)
                    .OrderByDescending(r => r.Fecha)
                    .Take(5)
                    .ToListAsync(),
                EventosProximos = await _db.Eventos.CountAsync(e => e.Estado == EstadoEvento.Activo && e.FechaHora >= Fechas.Ahora),
                ProximosEventos = await _db.Eventos
                    .Where(e => e.Estado == EstadoEvento.Activo && e.FechaHora >= Fechas.Ahora)
                    .OrderBy(e => e.FechaHora)
                    .Take(5)
                    .Select(e => new EventoTarjeta
                    {
                        Evento = e,
                        Aceptados = e.Solicitudes.Count(s => s.Estado == EstadoSolicitud.Aceptada)
                    })
                    .ToListAsync()
            };
            return View(model);
        }

        // ---------- EVENTOS (moderación) ----------
        // GET: /Admin/Eventos?filtro=ocultos
        public async Task<IActionResult> Eventos(string? filtro)
        {
            var consulta = _db.Eventos.Include(e => e.Anfitrion).AsQueryable();
            var ahora = Fechas.Ahora;

            consulta = filtro switch
            {
                "proximos" => consulta.Where(e => e.FechaHora >= ahora && e.Estado == EstadoEvento.Activo),
                "oficiales" => consulta.Where(e => e.EsOficial),
                "ocultos" => consulta.Where(e => e.Estado == EstadoEvento.Oculto),
                "pasados" => consulta.Where(e => e.FechaHora < ahora),
                _ => consulta
            };

            ViewBag.Filtro = filtro;
            var filas = await consulta
                .OrderByDescending(e => e.FechaHora)
                .Select(e => new EventoTarjeta
                {
                    Evento = e,
                    Aceptados = e.Solicitudes.Count(s => s.Estado == EstadoSolicitud.Aceptada)
                })
                .ToListAsync();
            return View(filas);
        }

        // POST: /Admin/OcultarEvento/5  -> si está visible lo oculta; si está oculto lo vuelve a mostrar
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> OcultarEvento(int id)
        {
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null) return NotFound();

            evento.Estado = evento.Estado == EstadoEvento.Oculto ? EstadoEvento.Activo : EstadoEvento.Oculto;
            await _db.SaveChangesAsync();
            TempData["Mensaje"] = evento.Estado == EstadoEvento.Oculto
                ? $"\"{evento.Titulo}\" ya no aparece en Explorar."
                : $"\"{evento.Titulo}\" vuelve a estar visible.";
            return RedirectToAction(nameof(Eventos));
        }

        // POST: /Admin/EliminarEvento/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EliminarEvento(int id)
        {
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null) return NotFound();

            _fotos.Borrar(evento.FotoPortada);
            _db.Eventos.Remove(evento);
            await _db.SaveChangesAsync();
            TempData["Mensaje"] = $"Se eliminó \"{evento.Titulo}\".";
            return RedirectToAction(nameof(Eventos));
        }

        // ---------- MI CUENTA ----------
        // GET: /Admin/MiCuenta  -> los datos del admin, sin salir del panel
        public async Task<IActionResult> MiCuenta()
        {
            var miId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var admin = await _db.Usuarios.FindAsync(miId);
            if (admin == null) return RedirectToAction("Login", "Cuenta");
            return View(admin);
        }

        // ---------- USUARIOS ----------
        // GET: /Admin/Usuarios
        public async Task<IActionResult> Usuarios()
        {
            var filas = await _db.Usuarios
                .Select(u => new UsuarioAdminFila
                {
                    Usuario = u,
                    Reportes = _db.Reportes.Count(r => r.UsuarioReportadoId == u.Id)
                })
                .ToListAsync();

            // Los más reportados primero
            filas = filas.OrderByDescending(f => f.Reportes)
                         .ThenBy(f => f.Usuario.NombreUsuario)
                         .ToList();
            return View(filas);
        }

        // GET: /Admin/EditarUsuario/5  -> formulario con los datos actuales
        [HttpGet]
        public async Task<IActionResult> EditarUsuario(int id)
        {
            var usuario = await _db.Usuarios.FindAsync(id);
            if (usuario == null || usuario.EsAdmin) return NotFound();

            return View(new EditarUsuarioAdminViewModel
            {
                Id = usuario.Id,
                NombreUsuario = usuario.NombreUsuario,
                Email = usuario.Email,
                FechaNacimiento = usuario.FechaNacimiento
            });
        }

        // POST: /Admin/EditarUsuario/5  -> valida en el servidor y guarda
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditarUsuario(EditarUsuarioAdminViewModel model)
        {
            var usuario = await _db.Usuarios.FindAsync(model.Id);
            if (usuario == null || usuario.EsAdmin) return NotFound();

            // Sin espacios sobrantes al principio o al final
            model.NombreUsuario = model.NombreUsuario?.Trim() ?? "";
            model.Email = model.Email?.Trim() ?? "";

            // VALIDACIÓN EN EL BACK-END del dato sensible: ni el admin puede guardar un menor de 18
            var errorEdad = Edad.Validar(model.FechaNacimiento);
            if (errorEdad != null)
                ModelState.AddModelError(nameof(model.FechaNacimiento), errorEdad);

            // El email y el nombre no pueden ser de OTRA persona
            if (await _db.Usuarios.AnyAsync(u => u.Email == model.Email && u.Id != model.Id))
                ModelState.AddModelError(nameof(model.Email), "Ya existe una cuenta con este email");
            if (await _db.Usuarios.AnyAsync(u => u.NombreUsuario == model.NombreUsuario && u.Id != model.Id))
                ModelState.AddModelError(nameof(model.NombreUsuario), "Ese nombre de usuario ya está ocupado");

            if (!ModelState.IsValid) return View(model);

            usuario.NombreUsuario = model.NombreUsuario;
            usuario.Email = model.Email;
            usuario.FechaNacimiento = model.FechaNacimiento;
            await _db.SaveChangesAsync();

            TempData["Mensaje"] = $"Se actualizó a {usuario.NombreUsuario}.";
            return RedirectToAction(nameof(Usuarios));
        }

        // GET: /Admin/EliminarUsuario/5  -> pantalla de confirmación con sus reportes
        [HttpGet]
        public async Task<IActionResult> EliminarUsuario(int id)
        {
            var usuario = await _db.Usuarios.FindAsync(id);
            if (usuario == null) return NotFound();

            ViewBag.Reportes = await _db.Reportes
                .Where(r => r.UsuarioReportadoId == id)
                .Include(r => r.Motivo).ThenInclude(m => m!.Categoria)
                .OrderByDescending(r => r.Fecha)
                .ToListAsync();
            return View(usuario);
        }

        // POST: /Admin/EliminarUsuario/5  -> lo borra de verdad (y sus reportes, por la cascada)
        [HttpPost, ActionName("EliminarUsuario")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EliminarUsuarioConfirmado(int id)
        {
            var usuario = await _db.Usuarios.FindAsync(id);
            if (usuario == null) return NotFound();

            // Un admin no se puede borrar a sí mismo ni a otro admin desde aquí
            var miId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (usuario.Id == miId || usuario.EsAdmin)
            {
                TempData["Mensaje"] = "No puedes eliminar una cuenta de administrador.";
                return RedirectToAction(nameof(Usuarios));
            }

            // Sus eventos se borran solos (cascada), pero las portadas están en el disco: las borramos a mano
            foreach (var portada in await _db.Eventos.Where(e => e.AnfitrionId == id).Select(e => e.FotoPortada).ToListAsync())
                _fotos.Borrar(portada);
            _fotos.Borrar(usuario.FotoPerfil);
            _db.Usuarios.Remove(usuario);
            await _db.SaveChangesAsync();
            TempData["Mensaje"] = $"Se eliminó a {usuario.NombreUsuario}.";
            return RedirectToAction(nameof(Usuarios));
        }

        // ---------- FLAGUEAR UN PERFIL ----------
        // GET: /Admin/NuevoReporte?usuarioId=5  (usuarioId es opcional: deja ese perfil ya escogido)
        [HttpGet]
        public async Task<IActionResult> NuevoReporte(int? usuarioId)
        {
            var model = new NuevoReporteViewModel { UsuarioReportadoId = usuarioId ?? 0 };
            await CargarDropdowns(model);
            return View(model);
        }

        // POST: /Admin/NuevoReporte
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> NuevoReporte(NuevoReporteViewModel model)
        {
            // Validación en el BACK-END: aunque alguien edite el HTML o mande
            // el formulario a mano, aquí revisamos que los IDs existan de verdad.
            if (!await _db.Usuarios.AnyAsync(u => u.Id == model.UsuarioReportadoId))
                ModelState.AddModelError(nameof(model.UsuarioReportadoId), "Ese perfil no existe");

            var motivo = await _db.MotivosReporte.FindAsync(model.MotivoId);
            if (motivo == null || motivo.CategoriaReporteId != model.CategoriaId)
                ModelState.AddModelError(nameof(model.MotivoId), "Ese motivo no pertenece a la categoría escogida");

            if (!ModelState.IsValid)
            {
                await CargarDropdowns(model);
                return View(model);
            }

            _db.Reportes.Add(new Reporte
            {
                UsuarioReportadoId = model.UsuarioReportadoId,
                MotivoReporteId = model.MotivoId,
                Comentario = model.Comentario
            });
            await _db.SaveChangesAsync();

            TempData["Mensaje"] = "Reporte guardado.";
            return RedirectToAction(nameof(Usuarios));
        }

        // GET: /Admin/MotivosPorCategoria?categoriaId=2
        // Lo llama el JavaScript del formulario: al cambiar la categoría,
        // pide solo los motivos de esa categoría y rellena el segundo dropdown.
        [HttpGet]
        public async Task<IActionResult> MotivosPorCategoria(int categoriaId)
        {
            var motivos = await _db.MotivosReporte
                .Where(m => m.CategoriaReporteId == categoriaId)
                .OrderBy(m => m.Nombre)
                .Select(m => new { m.Id, m.Nombre })
                .ToListAsync();
            return Json(motivos);
        }

        // ---------- OBSERVABILIDAD ----------
        // GET: /Admin/Observabilidad  -> las trazas: qué pasó dentro de la app
        // (idea del paper "Mining design patterns from distributed execution traces")
        public async Task<IActionResult> Observabilidad()
        {
            ViewBag.Total = await _db.Trazas.CountAsync();
            ViewBag.Fallas = await _db.Trazas.CountAsync(t => t.Resultado == ResultadoTraza.Falla);

            // Las 100 más recientes (el Id más alto = la que pasó al último)
            var ultimas = await _db.Trazas
                .OrderByDescending(t => t.Id)
                .Take(100)
                .ToListAsync();
            return View(ultimas);
        }

        // ---------- LABORATORIO DE CONSULTAS (challenge de ORM) ----------
        // GET: /Admin/Consulta
        // Una consulta LINQ de ejemplo para cambiarla EN VIVO y ver qué pasa:
        //   - Where   = FILTRAR filas         (WHERE en SQL)
        //   - Select  = ESCOGER columnas, RENOMBRARLAS y CALCULAR otras nuevas (SELECT ... AS ...)
        //   - OrderBy = ORDENAR               (ORDER BY)
        // La página muestra el resultado en una tabla Y el SQL que Entity Framework generó.
        // La tabla se arma sola con los nombres que pongas en el Select: no hay que tocar la vista.
        public async Task<IActionResult> Consulta()
        {
            var consulta = _db.Eventos
                .Where(e => e.Estado == EstadoEvento.Activo)               // FILTRAR: solo los activos
                .OrderBy(e => e.FechaHora)                                  // ORDENAR: el más próximo primero
                .Select(e => new                                            // COLUMNAS (y sus nombres nuevos)
                {
                    Hang = e.Titulo,                                        // renombrada: Titulo -> Hang
                    Anfitrion = e.Anfitrion!.NombreUsuario,                 // de OTRA tabla: EF hace el JOIN
                    e.Zona,                                                 // se queda con su nombre
                    Cuando = e.FechaHora,
                    Tipo = e.EsPublico ? "Público" : "Privado",             // calculada: CASE WHEN en SQL
                    Van = e.Solicitudes.Count(s => s.Estado == EstadoSolicitud.Aceptada), // calculada: subconsulta COUNT
                    e.Cupo
                });

            var filas = await consulta.Take(100).ToListAsync();
            return View(ConsultaViewModel.Desde(filas, consulta.ToQueryString()));
        }

        // Llena las listas de los 3 dropdowns
                // ---------- MODO CAOS (inyección de fallas) ----------
        // GET: /Admin/ModoCaos
        public IActionResult ModoCaos() => View(_caos);

        // POST: /Admin/ModoCaos  -> guarda la probabilidad de falla de cada servicio
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ModoCaos(Dictionary<string, int> probabilidades)
        {
            foreach (var servicio in Caos.ServiciosDisponibles)
                _caos.Configurar(servicio, probabilidades.TryGetValue(servicio, out var p) ? p : 0);

            TempData["Mensaje"] = _caos.Activo ? "Modo caos ACTIVADO 💥" : "Modo caos apagado.";
            return RedirectToAction(nameof(ModoCaos));
        }

        // POST: /Admin/ApagarCaos  -> todo vuelve a la normalidad
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult ApagarCaos()
        {
            _caos.ApagarTodo();
            TempData["Mensaje"] = "Modo caos apagado.";
            return RedirectToAction(nameof(ModoCaos));
        }

        // POST: /Admin/ProbarCaos  -> usa el servicio 10 veces y anota cada intento como traza
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ProbarCaos(string servicio)
        {
            if (!Caos.ServiciosDisponibles.Contains(servicio)) return BadRequest();

            var fallas = 0;
            for (var i = 0; i < 10; i++)
            {
                try
                {
                    await _rastreador.MedirAsync("PruebaCaos", servicio, () =>
                    {
                        _caos.TalVezFallar(servicio);
                        return Task.FromResult(true);
                    });
                }
                catch (FallaInyectadaException)
                {
                    fallas++;
                }
            }

            TempData["Mensaje"] = $"Probé {servicio} 10 veces: {fallas} fallaron. Míralo en Observabilidad.";
            return RedirectToAction(nameof(ModoCaos));
        }

        private async Task CargarDropdowns(NuevoReporteViewModel model)
        {
            ViewBag.Usuarios = new SelectList(
                await _db.Usuarios.Where(u => !u.EsAdmin).OrderBy(u => u.NombreUsuario).ToListAsync(),
                "Id", "NombreUsuario", model.UsuarioReportadoId);

            ViewBag.Categorias = new SelectList(
                await _db.CategoriasReporte.OrderBy(c => c.Id).ToListAsync(),
                "Id", "Nombre", model.CategoriaId);

            // Si ya había categoría (ej: volvió con un error), se cargan sus motivos
            ViewBag.Motivos = new SelectList(
                await _db.MotivosReporte.Where(m => m.CategoriaReporteId == model.CategoriaId)
                    .OrderBy(m => m.Nombre).ToListAsync(),
                "Id", "Nombre", model.MotivoId);
        }
    }
}
