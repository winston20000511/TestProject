namespace TestProject.Model.Entities
{
    public class MyOfficeAcpdModel
    {
        public string ACPD_SID { get; set; } = string.Empty;
        public string ACPD_Cname { get; set; } = string.Empty;
        public string ACPD_Email { get; set; } = string.Empty;
        public bool IsDeleted { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
}
