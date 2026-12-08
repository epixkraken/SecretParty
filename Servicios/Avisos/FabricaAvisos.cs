namespace SecretParty.Servicios
{
    // PATRÓN FACTORY (fábrica): una clase cuyo único trabajo es ENTREGARTE el objeto correcto.
    // Tú le dices "quiero el correo de Aceptado" y ella te da la plantilla que sabe armarlo.
    // Quien la usa (Avisos) no sabe qué clases existen ni cómo se crean.
    public interface IFabricaAvisos
    {
        IPlantillaAviso Crear(TipoAviso tipo);
    }

    public class FabricaAvisos : IFabricaAvisos
    {
        private readonly Dictionary<TipoAviso, IPlantillaAviso> _plantillas;

        // La inyección de dependencias le pasa TODAS las clases que cumplen IPlantillaAviso
        // (Program.cs las registra solas). Por eso aquí no hay un switch con cada tipo:
        // una plantilla nueva aparece sola en esta lista, sin modificar la fábrica (Open/Closed).
        public FabricaAvisos(IEnumerable<IPlantillaAviso> plantillas)
        {
            _plantillas = plantillas.ToDictionary(p => p.Tipo);
        }

        public IPlantillaAviso Crear(TipoAviso tipo) =>
            _plantillas.TryGetValue(tipo, out var plantilla)
                ? plantilla
                : throw new InvalidOperationException($"No hay una plantilla para el aviso {tipo}");
    }
}
