using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecretParty.Data;
using SecretParty.Models;
using SecretParty.Servicios;

namespace SecretParty.Controllers
{
    // Todo lo de los "hangs": explorar, crear, editar, pedir entrar y aceptar solicitudes.
    [Authorize]
    public class EventosController : Controller
    {
        private readonly AppDbContext _db;
        private readonly IAlmacenFotos _fotos;
        private readonly IBuscadorCanciones _canciones;
        private readonly IAvisos _avisos;

        public EventosController(AppDbContext db, IAlmacenFotos fotos, IBuscadorCanciones canciones, IAvisos avisos)
        {
            _db = db;
            _fotos = fotos;
            _canciones = canciones;
            _avisos = avisos;
        }

        // El Id de quien está usando la app, sacado de la cookie (nunca de la URL)
        private int MiId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        private bool SoyAdmin => User.IsInRole("Admin");

        // ================= EXPLORAR =================
        // De a cuántos hangs se muestran (una fila de la cuadrícula en compu)
        public const int PorPagina = 3;

        // GET: /Eventos?buscar=karaoke&tipo=privado&cantidad=6
        // cantidad = cuántos mostrar. Sin JavaScript, "Cargar más" es un link que pide cantidad + 3.
        public async Task<IActionResult> Index(string? buscar, string? tipo, int cantidad = PorPagina)
        {
            var consulta = ConsultaExplorar(buscar, tipo);
            var miId = MiId;

            // El ADMIN ve todos (modera); los usuarios, de 3 en 3
            if (SoyAdmin)
            {
                return View(new ExplorarViewModel
                {
                    Buscar = buscar,
                    Tipo = tipo,
                    Eventos = await ATarjetas(consulta).ToListAsync()
                });
            }

            cantidad = Math.Clamp(cantidad, PorPagina, 60);
            var total = await consulta.CountAsync();
            return View(new ExplorarViewModel
            {
                Buscar = buscar,
                Tipo = tipo,
                Total = total,
                Eventos = await ATarjetas(consulta.Take(cantidad)).ToListAsync(),
                Descartados = await _db.Descartes.CountAsync(d => d.UsuarioId == miId)
            });
        }

        // GET: /Eventos/Mas?saltar=3&buscar=...&tipo=...
        // Lo llama el botón "Cargar más" (explorar.js): devuelve SOLO el HTML de las 3 tarjetas siguientes,
        // que el JavaScript pega al final de la cuadrícula. Así no se recarga toda la página.
        // saltar = cuántas tarjetas hay ya en pantalla. Como las descartadas y las que te gustaron
        // ya no entran en la consulta, contar las que quedan en pantalla da el punto exacto donde seguir.
        public async Task<IActionResult> Mas(string? buscar, string? tipo, int saltar)
        {
            if (SoyAdmin) return BadRequest();
            var lista = await ATarjetas(ConsultaExplorar(buscar, tipo).Skip(Math.Max(0, saltar)).Take(PorPagina)).ToListAsync();
            ViewData["Buscar"] = buscar;
            ViewData["Tipo"] = tipo;
            return PartialView("_CartasHang", lista);
        }

        // La consulta de Explorar, compartida por Index y Mas
        private IQueryable<Evento> ConsultaExplorar(string? buscar, string? tipo)
        {
            var ahora = Fechas.Ahora;

            // Solo eventos activos y que todavía no pasan
            var consulta = _db.Eventos.Where(e => e.Estado == EstadoEvento.Activo && e.FechaHora >= ahora);

            if (!string.IsNullOrWhiteSpace(buscar))
            {
                var texto = buscar.Trim().ToLower();
                consulta = consulta.Where(e => e.Titulo.ToLower().Contains(texto)
                                            || e.Zona.ToLower().Contains(texto)
                                            || (e.Descripcion != null && e.Descripcion.ToLower().Contains(texto)));
            }

            if (tipo == "publico") consulta = consulta.Where(e => e.EsPublico);
            else if (tipo == "privado") consulta = consulta.Where(e => !e.EsPublico);

            // Usuarios normales: solo salen los hangs que todavía no "viste":
            // ni los tuyos, ni a los que ya pediste entrar (❤️), ni los que descartaste (❌).
            // El admin ve todos, porque él modera, no se apunta.
            if (!SoyAdmin)
            {
                var miId = MiId;
                consulta = consulta.Where(e => e.AnfitrionId != miId
                    && !e.Solicitudes.Any(s => s.UsuarioId == miId)
                    && !_db.Descartes.Any(d => d.EventoId == e.Id && d.UsuarioId == miId));
            }

            // Los oficiales de Secret Party van primero; después, el más próximo; el Id desempata
            // (un orden FIJO es necesario para que "Cargar más" no repita ni salte hangs).
            return consulta.Include(e => e.Anfitrion)
                .OrderByDescending(e => e.EsOficial).ThenBy(e => e.FechaHora).ThenBy(e => e.Id);
        }

        // ================= ❌ NO ME INTERESA =================
        // POST: /Eventos/Descartar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Descartar(int id, string? buscar, string? tipo)
        {
            var miId = MiId;
            // Solo si el evento existe y no estaba descartado ya (el índice único también lo protege)
            if (await _db.Eventos.AnyAsync(e => e.Id == id)
                && !await _db.Descartes.AnyAsync(d => d.EventoId == id && d.UsuarioId == miId))
            {
                _db.Descartes.Add(new Descarte { EventoId = id, UsuarioId = miId, Fecha = Fechas.Ahora });
                await _db.SaveChangesAsync();
            }

            // Si lo pidió el JavaScript (la tarjeta se va volando), respondemos JSON; si no, volvemos a Explorar
            if (EsFetch) return Json(new { ok = true });
            return RedirectToAction(nameof(Index), new { buscar, tipo });
        }

        // POST: /Eventos/VolverAVer  -> borra mis descartes: los hangs vuelven a salir en Explorar
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> VolverAVer()
        {
            var miId = MiId;
            await _db.Descartes.Where(d => d.UsuarioId == miId).ExecuteDeleteAsync();
            TempData["Mensaje"] = "Listo, vuelven a salir los hangs que habías descartado.";
            return RedirectToAction(nameof(Index));
        }

        // true si la petición la hizo nuestro JavaScript con fetch (explorar.js manda esta cabecera)
        private bool EsFetch => Request.Headers["X-Requested-With"] == "fetch";

        // ================= MAPA: "¿qué pasa cerca?" =================
        // GET: /Eventos/Mapa
        // PRIVACIDAD: NO ponemos el pin en la dirección real (sería regalar la dirección de un hang privado).
        // Cada hang sale en un punto "al azar" alrededor de Quito. El azar usa el Id como semilla,
        // así el mismo hang siempre cae en el mismo lugar (no salta cada vez que recargas).
        public async Task<IActionResult> Mapa()
        {
            var ahora = Fechas.Ahora;
            var eventos = await _db.Eventos
                .Where(e => e.Estado == EstadoEvento.Activo && e.FechaHora >= ahora)
                .OrderBy(e => e.FechaHora)
                .Take(100)
                .ToListAsync();

            // Solo mandamos al navegador lo que se puede ver en público: NUNCA la dirección
            var puntos = eventos.Select(e => new PuntoMapa
            {
                Id = e.Id,
                Titulo = e.Titulo,
                Zona = e.Zona,
                Fecha = Fechas.Corta(e.FechaHora),
                EsPublico = e.EsPublico,
                EsOficial = e.EsOficial,
                Lat = CentroQuito.Lat + (Azar(e.Id, 1) - 0.5) * 0.07,  // ~±4 km norte-sur
                Lng = CentroQuito.Lng + (Azar(e.Id, 2) - 0.5) * 0.04,  // ~±2 km este-oeste (Quito es alargado)
            }).ToList();

            return View(puntos);
        }

        private static readonly (double Lat, double Lng) CentroQuito = (-0.1807, -78.4678);

        // Un número "al azar" entre 0 y 1 que SIEMPRE es el mismo para el mismo Id (función hash "splitmix64").
        // No usamos new Random(id): con Ids seguidos (1, 2, 3) daba números casi iguales y los pines salían en fila.
        private static double Azar(int id, ulong sal)
        {
            ulong z = (ulong)id * 0x9E3779B97F4A7C15UL + sal * 0xD1B54A32D192ED03UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 11) * (1.0 / (1UL << 53)); // los 53 bits de arriba -> double entre 0 y 1
        }

        // ================= MY HANGS =================
        // GET: /Eventos/MisHangs
        public async Task<IActionResult> MisHangs()
        {
            var ahora = Fechas.Ahora;
            var miId = MiId;

            var model = new MisHangsViewModel
            {
                Organizo = await ATarjetas(_db.Eventos
                    .Where(e => e.AnfitrionId == miId && e.FechaHora >= ahora)
                    .OrderBy(e => e.FechaHora)).ToListAsync(),

                Voy = await ATarjetas(_db.Eventos
                    .Where(e => e.FechaHora >= ahora && e.Solicitudes.Any(s => s.UsuarioId == miId && s.Estado == EstadoSolicitud.Aceptada))
                    .OrderBy(e => e.FechaHora)).ToListAsync(),

                Pendientes = await ATarjetas(_db.Eventos
                    .Where(e => e.FechaHora >= ahora && e.Solicitudes.Any(s => s.UsuarioId == miId && s.Estado == EstadoSolicitud.Pendiente))
                    .OrderBy(e => e.FechaHora)).ToListAsync(),

                Pasados = await ATarjetas(_db.Eventos
                    .Where(e => e.FechaHora < ahora && (e.AnfitrionId == miId
                             || e.Solicitudes.Any(s => s.UsuarioId == miId && s.Estado == EstadoSolicitud.Aceptada)))
                    .OrderByDescending(e => e.FechaHora)
                    .Take(12)).ToListAsync()
            };
            return View(model);
        }

        // ================= DETALLE =================
        // GET: /Eventos/Detalle/5
        public async Task<IActionResult> Detalle(int id)
        {
            var miId = MiId;
            var evento = await _db.Eventos.Include(e => e.Anfitrion).FirstOrDefaultAsync(e => e.Id == id);
            if (evento == null) return NotFound();

            var soyAnfitrion = evento.AnfitrionId == miId;

            // Un evento oculto por el admin solo lo ven su anfitrión y el admin
            if (evento.Estado == EstadoEvento.Oculto && !soyAnfitrion && !SoyAdmin) return NotFound();

            var miSolicitud = await _db.Solicitudes.FirstOrDefaultAsync(s => s.EventoId == id && s.UsuarioId == miId);

            var model = new EventoDetalleViewModel
            {
                Evento = evento,
                MiSolicitud = miSolicitud,
                SoyAnfitrion = soyAnfitrion,
                SoyAdmin = SoyAdmin,
                YaPaso = evento.FechaHora < Fechas.Ahora,
                Invitados = await _db.Solicitudes
                    .Where(s => s.EventoId == id && s.Estado == EstadoSolicitud.Aceptada)
                    .OrderBy(s => s.Fecha)
                    .Select(s => s.Usuario!)
                    .ToListAsync(),
                PendientesCount = soyAnfitrion
                    ? await _db.Solicitudes.CountAsync(s => s.EventoId == id && s.Estado == EstadoSolicitud.Pendiente)
                    : 0,

                // LA REGLA DE PRIVACIDAD, decidida en el servidor:
                // ve la dirección el anfitrión, el admin (para moderar) o un invitado ACEPTADO.
                PuedeVerDireccion = soyAnfitrion || SoyAdmin || miSolicitud?.Estado == EstadoSolicitud.Aceptada
            };
            return View(model);
        }

        // ================= CREAR =================
        // GET: /Eventos/Crear
        [HttpGet]
        public IActionResult Crear()
        {
            // Por defecto: dentro de una semana, a las 21:00
            var model = new EventoFormViewModel { FechaHora = Fechas.Ahora.Date.AddDays(7).AddHours(21) };
            return View("Formulario", model);
        }

        // POST: /Eventos/Crear
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Crear(EventoFormViewModel model)
        {
            ValidarFormulario(model);
            if (!ModelState.IsValid) return View("Formulario", model);

            var evento = new Evento
            {
                AnfitrionId = MiId,        // el anfitrión SIEMPRE es quien tiene la sesión
                EsOficial = SoyAdmin,      // si lo crea el admin, es oficial de Secret Party
                FechaCreacion = Fechas.Ahora
            };
            CopiarDatos(model, evento);

            if (model.Foto != null)
                evento.FotoPortada = await _fotos.Guardar(model.Foto, "eventos");

            _db.Eventos.Add(evento);
            await _db.SaveChangesAsync();

            TempData["Mensaje"] = "¡Tu hang está publicado! 🎉";
            return RedirectToAction(nameof(Detalle), new { id = evento.Id });
        }

        // ================= EDITAR =================
        // GET: /Eventos/Editar/5
        [HttpGet]
        public async Task<IActionResult> Editar(int id)
        {
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null || evento.AnfitrionId != MiId) return NotFound(); // solo el anfitrión

            return View("Formulario", new EventoFormViewModel
            {
                Id = evento.Id,
                Titulo = evento.Titulo,
                Descripcion = evento.Descripcion,
                FechaHora = evento.FechaHora,
                Zona = evento.Zona,
                Direccion = evento.Direccion,
                Cupo = evento.Cupo,
                EsPublico = evento.EsPublico,
                FotoActual = evento.FotoPortada,
                CancionTitulo = evento.CancionTitulo,
                CancionArtista = evento.CancionArtista,
                CancionPortada = evento.CancionPortada,
                CancionPreview = evento.CancionPreview
            });
        }

        // POST: /Eventos/Editar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Editar(EventoFormViewModel model)
        {
            var evento = await _db.Eventos.FindAsync(model.Id);
            if (evento == null || evento.AnfitrionId != MiId) return NotFound();

            ValidarFormulario(model);

            // No puedes bajar el cupo por debajo de la gente que ya aceptaste
            var aceptados = await _db.Solicitudes.CountAsync(s => s.EventoId == evento.Id && s.Estado == EstadoSolicitud.Aceptada);
            if (model.Cupo < aceptados)
                ModelState.AddModelError(nameof(model.Cupo), $"Ya aceptaste a {aceptados} personas, el cupo no puede ser menor");

            model.FotoActual = evento.FotoPortada;
            if (!ModelState.IsValid) return View("Formulario", model);

            var eraPrivado = !evento.EsPublico;

            // Si cambió la fecha, el recordatorio por correo se vuelve a mandar para la fecha nueva
            if (model.FechaHora != evento.FechaHora) evento.RecordatorioEnviado = false;

            CopiarDatos(model, evento);

            if (model.Foto != null)
            {
                var vieja = evento.FotoPortada;
                evento.FotoPortada = await _fotos.Guardar(model.Foto, "eventos");
                _fotos.Borrar(vieja);
            }
            else if (model.QuitarFoto)
            {
                _fotos.Borrar(evento.FotoPortada);
                evento.FotoPortada = null;
            }

            // Si lo pasaste de privado a público, los que estaban esperando entran (mientras haya cupo)
            if (eraPrivado && evento.EsPublico)
            {
                var libres = evento.Cupo - aceptados;
                var esperando = await _db.Solicitudes
                    .Include(s => s.Usuario)
                    .Where(s => s.EventoId == evento.Id && s.Estado == EstadoSolicitud.Pendiente)
                    .OrderBy(s => s.Fecha)
                    .Take(Math.Max(0, libres))
                    .ToListAsync();
                foreach (var s in esperando) s.Estado = EstadoSolicitud.Aceptada;

                await _db.SaveChangesAsync();
                foreach (var s in esperando) _avisos.Aceptado(evento, s.Usuario!); // correo: "¡estás dentro!"
            }

            await _db.SaveChangesAsync();
            TempData["Mensaje"] = "Cambios guardados.";
            return RedirectToAction(nameof(Detalle), new { id = evento.Id });
        }

        // ================= CANCELAR / ELIMINAR =================
        // POST: /Eventos/Cancelar/5  -> queda visible como "cancelado" para los invitados
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancelar(int id)
        {
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null || evento.AnfitrionId != MiId) return NotFound();

            evento.Estado = EstadoEvento.Cancelado;
            await _db.SaveChangesAsync();

            // Correo a todos los que iban o estaban esperando respuesta
            var avisar = await _db.Solicitudes
                .Where(s => s.EventoId == id && s.Estado != EstadoSolicitud.Rechazada)
                .Select(s => s.Usuario!)
                .ToListAsync();
            foreach (var u in avisar) _avisos.Cancelado(evento, u);
            TempData["Mensaje"] = "Cancelaste el hang. Tus invitados lo verán como cancelado.";
            return RedirectToAction(nameof(Detalle), new { id });
        }

        // POST: /Eventos/Eliminar/5  -> lo borra de verdad (y sus solicitudes, por la cascada)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Eliminar(int id)
        {
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null || evento.AnfitrionId != MiId) return NotFound();

            _fotos.Borrar(evento.FotoPortada);
            _db.Eventos.Remove(evento);
            await _db.SaveChangesAsync();
            TempData["Mensaje"] = "Hang eliminado.";
            return RedirectToAction(nameof(MisHangs));
        }

        // ================= QUIERO IR =================
        // POST: /Eventos/QuieroIr/5
        // Aquí está la regla PÚBLICO vs PRIVADO.
        [HttpPost]
        [ValidateAntiForgeryToken]
        // desdeExplorar = viene del ❤️ de Explorar (modo Tinder): al terminar volvemos a Explorar, no al detalle
        public async Task<IActionResult> QuieroIr(int id, string? mensaje, bool desdeExplorar = false, string? buscar = null, string? tipo = null)
        {
            var miId = MiId;
            var evento = await _db.Eventos.FindAsync(id);
            if (evento == null) return NotFound();

            // Validaciones del servidor (aunque el botón no aparezca, alguien podría mandar el POST a mano)
            string? error = null;
            if (SoyAdmin) error = "El admin modera los eventos, no se une a ellos.";
            else if (evento.AnfitrionId == miId) error = "Es tu propio hang 😉";
            else if (evento.Estado != EstadoEvento.Activo) error = "Este hang ya no está disponible.";
            else if (evento.FechaHora < Fechas.Ahora) error = "Este hang ya pasó.";
            else if (await _db.Solicitudes.AnyAsync(s => s.EventoId == id && s.UsuarioId == miId))
                error = "Ya pediste entrar a este hang.";
            else if (await _db.Solicitudes.CountAsync(s => s.EventoId == id && s.Estado == EstadoSolicitud.Aceptada) >= evento.Cupo)
                error = "Ya no hay cupo 😢";

            if (error != null)
            {
                if (EsFetch) return Json(new { ok = false, mensaje = error });
                TempData["Mensaje"] = error;
                return desdeExplorar
                    ? RedirectToAction(nameof(Index), new { buscar, tipo })
                    : RedirectToAction(nameof(Detalle), new { id });
            }

            mensaje = mensaje?.Trim();
            if (mensaje?.Length > 300) mensaje = mensaje[..300];

            _db.Solicitudes.Add(new Solicitud
            {
                EventoId = id,
                UsuarioId = miId,
                Mensaje = string.IsNullOrEmpty(mensaje) ? null : mensaje,
                Fecha = Fechas.Ahora,
                // PÚBLICO -> entras directo.  PRIVADO -> el anfitrión decide.
                Estado = evento.EsPublico ? EstadoSolicitud.Aceptada : EstadoSolicitud.Pendiente
            });

            // El mensaje de la solicitud también es el PRIMER mensaje del chat con el anfitrión
            if (!string.IsNullOrEmpty(mensaje))
            {
                _db.Mensajes.Add(new Mensaje
                {
                    RemitenteId = miId,
                    DestinatarioId = evento.AnfitrionId,
                    EventoId = evento.Id,
                    Texto = mensaje,
                    Fecha = Fechas.Ahora
                });
            }
            await _db.SaveChangesAsync();

            // Correo al anfitrión. Avisos solo lo deja en la cola: esta petición no espera a Gmail.
            var anfitrion = await _db.Usuarios.FindAsync(evento.AnfitrionId);
            var yo = await _db.Usuarios.FindAsync(miId);
            if (anfitrion != null && yo != null)
            {
                if (evento.EsPublico) _avisos.NuevoInvitado(evento, anfitrion, yo);
                else _avisos.NuevaSolicitud(evento, anfitrion, yo, mensaje);
            }

            var exito = evento.EsPublico
                ? "¡Estás dentro! 🎉 Ya puedes ver la dirección."
                : "Solicitud enviada 💌 Cuando el anfitrión te acepte, verás la dirección.";
            // Confetti al entrar: de colores si es público, lila si es privado (lo dibuja confetti.js)
            var confetti = evento.EsPublico ? "publico" : "privado";
            if (EsFetch) return Json(new { ok = true, mensaje = exito, confetti });

            TempData["Mensaje"] = exito;
            TempData["Confetti"] = confetti;
            return desdeExplorar
                ? RedirectToAction(nameof(Index), new { buscar, tipo })
                : RedirectToAction(nameof(Detalle), new { id });
        }

        // POST: /Eventos/YaNoVoy/5  -> retira mi solicitud (pendiente o aceptada)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> YaNoVoy(int id)
        {
            var miId = MiId;
            var solicitud = await _db.Solicitudes.FirstOrDefaultAsync(s => s.EventoId == id && s.UsuarioId == miId);

            // Si te rechazaron, no puedes borrar la solicitud para volver a pedir (anti-spam)
            if (solicitud != null && solicitud.Estado != EstadoSolicitud.Rechazada)
            {
                _db.Solicitudes.Remove(solicitud);
                await _db.SaveChangesAsync();
                TempData["Mensaje"] = "Listo, ya no estás en la lista.";
            }
            return RedirectToAction(nameof(Detalle), new { id });
        }

        // ================= SOLICITUDES (para el anfitrión) =================
        // GET: /Eventos/Solicitudes  -> todas las solicitudes pendientes de MIS hangs
        public async Task<IActionResult> Solicitudes()
        {
            var miId = MiId;
            var ahora = Fechas.Ahora;
            var pendientes = await _db.Solicitudes
                .Include(s => s.Usuario)
                .Include(s => s.Evento)
                .Where(s => s.Evento!.AnfitrionId == miId
                         && s.Estado == EstadoSolicitud.Pendiente
                         && s.Evento.FechaHora >= ahora
                         && s.Evento.Estado == EstadoEvento.Activo)
                .OrderBy(s => s.Evento!.FechaHora).ThenBy(s => s.Fecha)
                .ToListAsync();
            return View(pendientes);
        }

        // POST: /Eventos/Responder/12?aceptar=true
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Responder(int id, bool aceptar, bool volverAlEvento = false)
        {
            var solicitud = await _db.Solicitudes
                .Include(s => s.Evento)
                .Include(s => s.Usuario)
                .FirstOrDefaultAsync(s => s.Id == id);

            // Solo el anfitrión de ESE evento puede responder
            if (solicitud == null || solicitud.Evento!.AnfitrionId != MiId) return NotFound();

            if (solicitud.Estado == EstadoSolicitud.Pendiente)
            {
                if (aceptar)
                {
                    var aceptados = await _db.Solicitudes.CountAsync(s => s.EventoId == solicitud.EventoId && s.Estado == EstadoSolicitud.Aceptada);
                    if (aceptados >= solicitud.Evento.Cupo)
                    {
                        TempData["Mensaje"] = "Ya llenaste el cupo. Súbelo en Editar si quieres aceptar a más gente.";
                    }
                    else
                    {
                        solicitud.Estado = EstadoSolicitud.Aceptada;
                        TempData["Mensaje"] = $"Aceptaste a {solicitud.Usuario!.NombreUsuario} 🎉 Ya puede ver la dirección.";

                        // Aviso automático por chat, para que la invitada se entere
                        _db.Mensajes.Add(new Mensaje
                        {
                            RemitenteId = MiId,
                            DestinatarioId = solicitud.UsuarioId,
                            EventoId = solicitud.EventoId,
                            Texto = $"¡Te acepté en «{solicitud.Evento.Titulo}»! 🎉 Ya puedes ver la dirección en el hang.",
                            Fecha = Fechas.Ahora
                        });
                    }
                }
                else
                {
                    solicitud.Estado = EstadoSolicitud.Rechazada;
                    TempData["Mensaje"] = $"Rechazaste a {solicitud.Usuario!.NombreUsuario}.";
                }
                await _db.SaveChangesAsync();

                // Correo "¡estás dentro!" (con la dirección), solo si de verdad quedó aceptada
                if (solicitud.Estado == EstadoSolicitud.Aceptada)
                    _avisos.Aceptado(solicitud.Evento, solicitud.Usuario!);
            }

            return volverAlEvento
                ? RedirectToAction(nameof(Detalle), new { id = solicitud.EventoId })
                : RedirectToAction(nameof(Solicitudes));
        }

        // ================= AYUDANTES =================

        // Convierte una consulta de eventos en tarjetas, contando los aceptados
        // y viendo si YO ya pedí entrar. Todo en UNA sola consulta SQL.
        private IQueryable<EventoTarjeta> ATarjetas(IQueryable<Evento> consulta)
        {
            var miId = MiId;
            return consulta.Select(e => new EventoTarjeta
            {
                Evento = e,
                Aceptados = e.Solicitudes.Count(s => s.Estado == EstadoSolicitud.Aceptada),
                MiEstado = e.Solicitudes
                    .Where(s => s.UsuarioId == miId)
                    .Select(s => (EstadoSolicitud?)s.Estado)
                    .FirstOrDefault()
            });
        }

        // ================= BUSCAR CANCIÓN =================
        // GET: /Eventos/BuscarCancion?q=miel   -> lo llama el JavaScript del formulario
        // Devuelve JSON: [{ titulo, artista, portada, preview }, ...]
        [HttpGet]
        public async Task<IActionResult> BuscarCancion(string? q)
        {
            q = q?.Trim();
            if (string.IsNullOrEmpty(q) || q.Length < 2 || q.Length > 80)
                return Json(Array.Empty<Cancion>());

            return Json(await _canciones.Buscar(q));
        }

        // Reglas que no se pueden expresar solo con [Required] / [Range]
        private void ValidarFormulario(EventoFormViewModel model)
        {
            if (model.FechaHora != null && model.FechaHora <= Fechas.Ahora)
                ModelState.AddModelError(nameof(model.FechaHora), "La fecha tiene que ser en el futuro");

            if (model.FechaHora > Fechas.Ahora.AddYears(1))
                ModelState.AddModelError(nameof(model.FechaHora), "Solo puedes crear hangs de aquí a un año");

            if (model.Foto != null)
            {
                var errorFoto = _fotos.Validar(model.Foto);
                if (errorFoto != null)
                    ModelState.AddModelError(nameof(model.Foto), errorFoto);
            }

            // La canción: los links tienen que ser de Apple (nadie puede colar otro link editando el HTML)
            if (!BuscadorCanciones.EsLinkDeApple(model.CancionPortada) || !BuscadorCanciones.EsLinkDeApple(model.CancionPreview))
                ModelState.AddModelError(nameof(model.CancionTitulo), "Elige la canción desde el buscador");
        }

        private static void CopiarDatos(EventoFormViewModel model, Evento evento)
        {
            // Canción: o viene completa (título + artista + portada), o no hay canción
            var hayCancion = !string.IsNullOrWhiteSpace(model.CancionTitulo)
                          && !string.IsNullOrWhiteSpace(model.CancionArtista)
                          && !string.IsNullOrWhiteSpace(model.CancionPortada);
            evento.CancionTitulo = hayCancion ? model.CancionTitulo!.Trim() : null;
            evento.CancionArtista = hayCancion ? model.CancionArtista!.Trim() : null;
            evento.CancionPortada = hayCancion ? model.CancionPortada : null;
            evento.CancionPreview = hayCancion ? model.CancionPreview : null;

            evento.Titulo = model.Titulo.Trim();
            evento.Descripcion = model.Descripcion?.Trim();
            evento.FechaHora = model.FechaHora!.Value;
            evento.Zona = model.Zona.Trim();
            evento.Direccion = model.Direccion.Trim();
            evento.Cupo = model.Cupo;
            evento.EsPublico = model.EsPublico;
        }
    }
}
