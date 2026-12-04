namespace SCA_MVC.Models
{
    public class ErrorViewModel
    {
        public string? RequestId { get; set; }

        public int Codigo { get; set; } = 500;

        public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
    }
}
