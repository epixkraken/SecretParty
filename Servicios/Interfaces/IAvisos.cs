using SecretParty.Models;

namespace SecretParty.Servicios
{
    // Contrato de "avisarle algo a un usuario". Los controladores solo dicen QUÉ pasó
    // (alguien se registró, aceptaron a alguien...). CÓMO llega el aviso (hoy un correo por Resend)
    // es problema de la clase que implemente esta interfaz.
    public interface IAvisos
    {
        void Bienvenida(Usuario u);
        void NuevaSolicitud(Evento e, Usuario anfitrion, Usuario invitado, string? mensaje);
        void NuevoInvitado(Evento e, Usuario anfitrion, Usuario invitado);
        void Aceptado(Evento e, Usuario invitado);
        void Cancelado(Evento e, Usuario invitado);
        void Recordatorio(Evento e, Usuario u, bool esAnfitrion);
    }
}
