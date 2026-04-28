using Microsoft.AspNetCore.Mvc; 
using Microsoft.Data.SqlClient;
using TASK_6.DTOs;
using System.Data;

namespace TASK_6.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AppointmentsController : ControllerBase
    {
        private readonly string _connectionString;

        public AppointmentsController(IConfiguration configuration)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection")!;
        }

        [HttpGet]
        public async Task<IActionResult> GetAppointments(
            [FromQuery] string? status,
            [FromQuery] string? patientLastName
            )
        {
            var appointments = new List<AppointmentListDto>();
            await using var connection = new SqlConnection(_connectionString);
            await using var command = new SqlCommand(@"
                SELECT
                    a.IdAppointment,
                    a.AppointmentDate,
                    a.Status,
                    a.Reason,
                    p.FirstName + N' ' + p.LastName AS PatientFullName,
                    p.Email AS PatientEmail
                FROM dbo.Appointments a
                JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
                WHERE (@Status IS NULL OR a.Status = @Status)
                  AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
                ORDER BY a.AppointmentDate;
            ", connection);

            command.Parameters.AddWithValue("@Status", (object?)status ?? DBNull.Value);
            command.Parameters.AddWithValue("@PatientLastName", (object?)patientLastName ?? DBNull.Value);

            await connection.OpenAsync();
            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                appointments.Add(new AppointmentListDto
                {
                    IdAppointment = reader.GetInt32(0),
                    AppointmentDate = reader.GetDateTime(1),
                    Status = reader.GetString(2),
                    Reason = reader.GetString(3),
                    PatientFullName = reader.GetString(4),
                    PatientEmail = reader.GetString(5)
                });
            }
            return Ok(appointments);
        }

        [HttpGet("{Id}", Name = nameof(GetAppointments))]
        public async Task<IActionResult> GetAppointments(int Id) { 
            await using var connection = new SqlConnection(_connectionString);
            await using var command = new SqlCommand(@"
                SELECT
                    a.IdAppointment,
                    a.AppointmentDate,
                    p.FirstName AS PatientFirstName,
                	p.LastName AS PatientLastName,
                    p.Email AS PatientEmail,
                	p.PhoneNumber AS PatientPhoneNumber,
                	d.IdDoctor,
                	d.FirstName AS DoctorFirstName,
                	d.LastName AS DoctorLastName,
                	d.LicenseNumber,
                	a.CreatedAt,
                	a.Status,
                    a.Reason,
                	a.InternalNotes
                FROM dbo.Appointments a
                JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
                JOIN dbo.Doctors d ON d.IdDoctor = a.IdDoctor
                WHERE (a.IdAppointment = @Id)
                ORDER BY a.AppointmentDate;
            ",connection);
            command.Parameters.AddWithValue("@Id", (object?)Id ?? DBNull.Value);

            await connection.OpenAsync();
            var appointmentDetails  = new AppointmentDetailsDto();

            await using var reader = await command.ExecuteReaderAsync();

            if (await reader.ReadAsync()) { 
                appointmentDetails.IdAppointment = reader.GetInt32(0);
                appointmentDetails.AppointmentDate = reader.GetDateTime(1);
                appointmentDetails.PatientFirstName = reader.GetString(2);
                appointmentDetails.PatientLastName = reader.GetString(3);
                appointmentDetails.PatientEmail = reader.GetString(4);
                appointmentDetails.PatientPhone = reader.GetString(5);
                appointmentDetails.IdDoctor = reader.GetInt32(6);
                appointmentDetails.DoctorFirstName = reader.GetString(7);
                appointmentDetails.DoctorLastName = reader.GetString(8);
                appointmentDetails.LicenseNumber = reader.GetString(9);
                appointmentDetails.CreatedAt = reader.GetDateTime(10);
                appointmentDetails.Status = reader.GetString(11);
                appointmentDetails.Reason = reader.GetString(12);
                appointmentDetails.InternalNotes = reader.IsDBNull(13) ? null : reader.GetString(13);

                return Ok(appointmentDetails);
            }
            return NotFound(new ErrorResponseDto($"Appointment with ID: {Id} not found"));
        }

        [HttpPost]
        public async Task<IActionResult> CreateAppointment([FromBody] CreateAppointmentRequestDto request)
        {
            if (request.AppointmentDate < DateTime.Now)
                return BadRequest(new ErrorResponseDto("Appointment date can't be in the past."));

            if(string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 250)
                return BadRequest(new ErrorResponseDto("Reason is required and must be less than 250 characters."));

             
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            
            await using var patientCommand = new SqlCommand(@"
                SELECT p.IsActive
                FROM dbo.Patients p
                WHERE (p.IdPatient = @Id)", connection);

            patientCommand.Parameters.AddWithValue("@Id", (object?)request.IdPatient);
            
            object? patientResult = await patientCommand.ExecuteScalarAsync();

            if (patientResult != null)
                if(!Convert.ToBoolean(patientResult))
                return NotFound(new ErrorResponseDto("Patient must be active"));
            else
                return NotFound(new ErrorResponseDto($"Patient with ID: {request.IdPatient} not found"));

            await using var doctorCommand = new SqlCommand(@"
                SELECT d.IsActive
                FROM dbo.Doctors d
                WHERE (d.IdDoctor = @Id)", connection); 

            doctorCommand.Parameters.AddWithValue("@Id", (object?)request.IdDoctor);

            object? doctorResult = await doctorCommand.ExecuteScalarAsync();

            if(doctorResult != null)
                if(!Convert.ToBoolean(doctorResult))
                    return NotFound(new ErrorResponseDto("Doctor must be active"));
            else
                return NotFound(new ErrorResponseDto($"Doctor with ID: {request.IdDoctor} not found"));

            await using var appointmentCommand = new SqlCommand(@"
                SELECT 1
                FROM dbo.Appointment a
                WHERE a.IdDoctor = @Id
                AND DATEPART(YEAR, a.AppointmentDate) = DATEPART(YEAR, @AppointmentDate)
                AND DATEPART(MONTH, a.AppointmentDate) = DATEPART(MONTH, @AppointmentDate)
                AND DATEPART(DAY, a.AppointmentDate) = DATEPART(DAY, @AppointmentDate)
                AND DATEPART(HOUR, a.AppointmentDate) = DATEPART(HOUR, @AppointmentDate)
                AND DATEPART(MINUTE, a.AppointmentDate) = DATEPART(MINUTE, @AppointmentDate)", connection);

            appointmentCommand.Parameters.AddWithValue("@Id", (object?)request.IdDoctor);
            appointmentCommand.Parameters.AddWithValue("@AppointmentDate", (object?)request.AppointmentDate ?? DBNull.Value);
       
            object? appointmentResult = await appointmentCommand.ExecuteScalarAsync();

            if (appointmentResult != null)
                return Conflict(new ErrorResponseDto("Another appointment scheduled at that time"));

            int newId;

            await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync())
            { 
                await using var insertCommand = new SqlCommand(@"
                    INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason)
                    OUTPUT INSERTED.IdAppointment
                    VALUES (@IdPatient, @IdDoctor, @AppointmentDate, 'Scheduled', @Reason);
                    SELECT SCOPE_IDENTITY();", connection, transaction);

                insertCommand.Parameters.AddWithValue("@IdPatient", request.IdPatient);
                insertCommand.Parameters.AddWithValue("@IdDoctor", request.IdDoctor);
                insertCommand.Parameters.AddWithValue("@AppointmentDate", request.AppointmentDate);
                insertCommand.Parameters.AddWithValue("@Reason", request.Reason);

                newId = (int)(await insertCommand.ExecuteScalarAsync())!;

                await transaction.CommitAsync();
            }

            return CreatedAtAction(nameof(GetAppointments), new { id = newId }, newId);
        }

        [HttpPut("{idAppointment:int}")]
        public async Task<ActionResult> UpdateAppointment(int idAppointment, UpdateAppointmentRequestDto request)
        {
            if (request.Status != "Scheduled" && request.Status != "Completed" && request.Status != "Canceled")
                return BadRequest(new ErrorResponseDto("Invalid status"));
            
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            await using var appointmentCommand = new SqlCommand(@"
                SELECT Status, AppointmentDate
                FROM dbo.Appointments a
                WHERE a.IdAppointment = @Id", connection);

            appointmentCommand.Parameters.AddWithValue("@Id", (object?)idAppointment);
            await using var reader = await appointmentCommand.ExecuteReaderAsync();

            if (await reader.ReadAsync()) { 
                string status = reader.GetString(0);
                DateTime appointmentDate = reader.GetDateTime(1);
                if (status == "Completed")
                    request.AppointmentDate = appointmentDate;
            }
            else
                return NotFound(new ErrorResponseDto($"Appointment with ID: {idAppointment} not found"));

            reader.Close();
            
            await using var patientCommand = new SqlCommand(@"
                SELECT p.isActive
                FROM dbo.Patients p
                WHERE (p.IdPatient = @Id)", connection);
            patientCommand.Parameters.AddWithValue("@Id", (object?)request.IdPatient);
            object? patientResult = await patientCommand.ExecuteScalarAsync();

            if (patientResult != null)
            {
                if (!Convert.ToBoolean(patientResult))
                    return NotFound(new ErrorResponseDto("Patient must be active"));
            }
            else
                return NotFound(new ErrorResponseDto($"Patient with ID: {request.IdPatient} not found"));
            
            await using var doctorCommand = new SqlCommand(@"
                SELECT d.isActive
                FROM dbo.Doctors d
                WHERE (d.IdDoctor = @Id)", connection);
            
            doctorCommand.Parameters.AddWithValue("@Id", (object?)request.IdDoctor);
            object? doctorResult = await doctorCommand.ExecuteScalarAsync();

            if (doctorResult != null) { 
                if (!Convert.ToBoolean(doctorResult))
                    return NotFound(new ErrorResponseDto("Doctor must be active"));
            }
            else
                return NotFound(new ErrorResponseDto($"Doctor with ID: {request.IdDoctor} not found"));

            await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync())
            {
                await using var command = new SqlCommand(@"
                UPDATE dbo.Appointments
                SET IdPatient = @IdPatient,
                IdDoctor = @IdDoctor,
                AppointmentDate = @AppointmentDate,
                Status = @Status,
                Reason = @Reason,
                InternalNotes = @InternalNotes
                WHERE IdAppointment = @Id; 
                ", connection,transaction);
                
                command.Parameters.AddWithValue("@Id", idAppointment);
                command.Parameters.AddWithValue("@IdPatient", request.IdPatient);
                command.Parameters.AddWithValue("@IdDoctor", request.IdDoctor);
                command.Parameters.AddWithValue("@AppointmentDate", request.AppointmentDate);
                command.Parameters.AddWithValue("@Reason", request.Reason);
                command.Parameters.AddWithValue("@Status", request.Status);
                command.Parameters.AddWithValue("@InternalNotes", (object?)request.InternalNotes ?? DBNull.Value);
                
                int rowsAffected = await command.ExecuteNonQueryAsync();
                Console.WriteLine($"Rows affected: {rowsAffected}");
                await transaction.CommitAsync();
            }
            return Ok(request);
        }
        [HttpDelete("{ idAppointment:int}")]
        public async Task<IActionResult> DeleteAppointment(int idAppointment) 
        { 
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();

            await using var appointmentCommand = new SqlCommand(@"
                SELECT Status
                FROM dbo.Appointments a
                WHERE a.IdAppointment = @Id", connection);

            appointmentCommand.Parameters.AddWithValue("@Id", (object?)idAppointment);
            object? appointmentResult = await appointmentCommand.ExecuteScalarAsync();

            if (appointmentResult != null) { 
                string status = Convert.ToString(appointmentResult);
                if (status == "Completed")
                    return Conflict(new ErrorResponseDto("Cannot delete a completed appointment"));
            }
            else
                return NotFound(new ErrorResponseDto($"Appointment with ID: {idAppointment} not found"));

            await using var deleteCommand = new SqlCommand(@"
                DELETE FROM dbo.Appointments
                WHERE IdAppointment = @Id", connection);

            deleteCommand.Parameters.AddWithValue("@Id", idAppointment);
            await deleteCommand.ExecuteNonQueryAsync();

            return NoContent();
        }
    }
}
