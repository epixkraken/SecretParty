using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using SecretParty.Models;

namespace SecretParty.Servicios
{
    // Una canción tal como la mostramos en la app
    public record Cancion(string Titulo, string Artista, string Portada, string? Preview);

    // Busca canciones en la API pública de iTunes (de Apple).
    //   - Es GRATIS y NO pide clave ni registro.
    //   - Por cada canción devuelve: nombre, artista, portada del disco y un preview de 30 segundos.
    //   Ej: https://itunes.apple.com/search?term=miel&media=music&entity=song&limit=6
    //
    // ¿Por qué la llamamos desde el SERVIDOR y no desde el JavaScript?
    //   1. Así podemos usar Retry + Fallback + trazas (Resiliencia), igual que el resto de la app.
    //   2. El navegador solo habla con NUESTRO servidor (no depende de que Apple permita CORS).
    //
    // CACHÉ (el tercer patrón del paper): si alguien ya buscó "bad bunny" hace poco,
    // la respuesta sale de la MEMORIA del servidor y no vamos hasta Apple.
    //   cache HIT  -> el dato estaba guardado: respuesta inmediata, iTunes ni se entera.
    //   cache MISS -> no estaba: vamos a iTunes y guardamos el resultado para la próxima.
    // En las trazas se ve igual que en el paper: un hit es solo "CacheCanciones";
    // un miss es "CacheCanciones" y DESPUÉS una llamada a "iTunes".
    public class BuscadorCanciones : IBuscadorCanciones
    {
        // Cuánto vive una búsqueda en la caché. Las canciones casi no cambian, así que 30 min está bien.
        public static readonly TimeSpan DuracionCache = TimeSpan.FromMinutes(30);

        private readonly HttpClient _http;
        private readonly IResiliencia _resiliencia;
        private readonly IMemoryCache _cache;
        private readonly IRastreador _rastreador;

        public BuscadorCanciones(HttpClient http, IResiliencia resiliencia, IMemoryCache cache, IRastreador rastreador)
        {
            _http = http;
            _resiliencia = resiliencia;
            _cache = cache;
            _rastreador = rastreador;
        }

        public async Task<List<Cancion>> Buscar(string texto)
        {
            // La clave ignora mayúsculas y espacios de más: "Bad Bunny " y "bad bunny" son la misma búsqueda
            var clave = "canciones:" + string.Join(' ', texto.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

            // 1. ¿Está en la caché?  -> CACHE HIT
            if (_cache.TryGetValue(clave, out List<Cancion>? guardadas) && guardadas != null)
            {
                await _rastreador.RegistrarAsync("BuscarCancion", "CacheCanciones", ResultadoTraza.Exito, "hit");
                return guardadas;
            }

            // 2. No está -> CACHE MISS: lo anotamos y vamos a iTunes
            await _rastreador.RegistrarAsync("BuscarCancion", "CacheCanciones", ResultadoTraza.Exito, "miss");

            var url = "https://itunes.apple.com/search?media=music&entity=song&limit=6&country=EC&term="
                      + Uri.EscapeDataString(texto);

            // RETRY: hasta 3 intentos a iTunes. FALLBACK: si no responde, lista vacía (la pantalla avisa).
            var usamosPlanB = false;
            var canciones = await _resiliencia.EjecutarAsync("BuscarCancion",
                "iTunes", async () => await PedirAItunes(url),
                "SinResultados", () =>
                {
                    usamosPlanB = true;
                    return Task.FromResult(new List<Cancion>());
                });

            // 3. Guardamos SOLO respuestas reales de iTunes. Si guardáramos el plan B (lista vacía),
            //    la búsqueda saldría vacía 30 minutos aunque iTunes ya hubiera vuelto.
            if (!usamosPlanB)
            {
                _cache.Set(clave, canciones, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = DuracionCache,
                    Size = 1 // cada búsqueda cuenta como 1 lugar (el máximo está en Program.cs)
                });
            }
            return canciones;
        }

        private async Task<List<Cancion>> PedirAItunes(string url)
        {
            using var respuesta = await _http.GetAsync(url);
            respuesta.EnsureSuccessStatusCode(); // si Apple responde error, esto lanza excepción -> reintento

            using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStreamAsync());
            var canciones = new List<Cancion>();

            foreach (var r in json.RootElement.GetProperty("results").EnumerateArray())
            {
                var titulo = Texto(r, "trackName");
                var artista = Texto(r, "artistName");
                var portada = Texto(r, "artworkUrl100");
                if (titulo == null || artista == null || portada == null) continue;

                // La portada viene de 100x100; pidiendo 300x300 se ve nítida
                portada = portada.Replace("100x100bb", "300x300bb");
                canciones.Add(new Cancion(titulo, artista, portada, Texto(r, "previewUrl")));
            }
            return canciones;
        }

        private static string? Texto(JsonElement e, string campo) =>
            e.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        // SEGURIDAD: la portada y el preview llegan desde el formulario (campos escondidos),
        // así que alguien podría cambiarlos por CUALQUIER link. Solo aceptamos links https de Apple.
        public static bool EsLinkDeApple(string? link)
        {
            if (string.IsNullOrEmpty(link)) return true; // vacío está bien (sin preview)
            return Uri.TryCreate(link, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && (uri.Host.EndsWith(".mzstatic.com") || uri.Host.EndsWith(".apple.com"));
        }
    }
}
