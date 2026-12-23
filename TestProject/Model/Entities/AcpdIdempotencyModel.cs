namespace TestProject.Model.Entities
{
    public class AcpdIdempotencyModel
    {
        public Guid IdempotencyKey { get; set; }
        public string ACPD_SID { get; set; } = string.Empty;
        public string RequestName { get; set; } = string.Empty;
        public string RequestEmail { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }
}
