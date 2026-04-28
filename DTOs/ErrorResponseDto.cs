namespace TASK_6.DTOs
{
    public class ErrorResponseDto
    {

        public ErrorResponseDto(string message) { 
            Message = message;
        }
        public string Message { get; set; } = string.Empty;
        public DateTime? Timestamp { get; set; } = DateTime.UtcNow;
    }
}
