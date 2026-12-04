namespace SCA_MVC.Services
{
    // Se quiso iniciar un servicio cuando ya había uno activo. Hay uno solo a la vez, en
    // cualquier lugar.
    public class ServicioYaActivoException : Exception
    {
        public ServicioYaActivoException() : base("Ya hay un servicio activo. Finalizalo antes de iniciar otro.")
        {
        }
    }
}
