namespace TestProject.Model.Entities
{
    public class AcpdAuditLogModel
    {
        public long LogId { get; set; }
        public string ACPD_SID { get; set; } = string.Empty;
        public string ColumnName { get; set; } = string.Empty;
        public string? OldValue { get; set; }
        public string? NewValue { get; set; }
        public DateTime ChangeAt { get; set; }
    }
}
