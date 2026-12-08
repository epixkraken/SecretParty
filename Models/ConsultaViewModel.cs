using SecretParty.Servicios;

namespace SecretParty.Models
{
    // Lo que muestra el laboratorio de consultas (/Admin/Consulta): el SQL que generó EF y una tabla.
    // La tabla se arma sola a partir de CUALQUIER Select: lee los nombres de las propiedades
    // (Hang, Anfitrion, Zona...) y los usa como columnas. Por eso puedes cambiar el Select en vivo
    // sin tocar la vista.
    public class ConsultaViewModel
    {
        public string Sql { get; set; } = "";
        public List<string> Columnas { get; set; } = new();
        public List<List<string>> Filas { get; set; } = new();

        public static ConsultaViewModel Desde<T>(IEnumerable<T> filas, string sql)
        {
            // Reflexión: "¿qué propiedades tiene el tipo T?" (las columnas del Select)
            var props = typeof(T).GetProperties();
            return new ConsultaViewModel
            {
                Sql = sql,
                Columnas = props.Select(p => p.Name).ToList(),
                Filas = filas.Select(f => props.Select(p => Texto(p.GetValue(f))).ToList()).ToList()
            };
        }

        private static string Texto(object? valor) => valor switch
        {
            null => "—",
            DateTime d => Fechas.Corta(d),
            bool b => b ? "Sí" : "No",
            _ => valor.ToString() ?? ""
        };
    }
}
