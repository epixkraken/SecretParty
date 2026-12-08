namespace SecretParty.Servicios
{
    // Contrato para guardar fotos. Hoy se guardan en el disco (wwwroot/uploads);
    // otra clase podría guardarlas en la nube sin cambiar los controladores.
    public interface IAlmacenFotos
    {
        string? Validar(IFormFile? archivo);
        Task<string> Guardar(IFormFile archivo, string carpeta);
        void Borrar(string? rutaPublica);
    }
}
