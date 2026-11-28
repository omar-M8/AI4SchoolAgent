using System.Text;
using AI4SchoolAgent.Models;
using Microsoft.EntityFrameworkCore;

namespace AI4SchoolAgent.Tools;

// Provides database-backed operations for querying and updating student records.
public class StudentsAgentTools {
    private readonly DbContext _dbContext;

    // Initializes a new instance of the StudentsAgentTools class.
    public StudentsAgentTools(DbContext dbContext) {
        _dbContext = dbContext;
    }

    // Retrieves a student's details by its unique identifier.
    public async Task<string> GetStudentDetailsByIdAsync(int studentId) {
        var student = await _dbContext.Set<Student>().FindAsync(studentId);

        return student != null

            ? $"Student {studentId}: {student.FirstName} {student.LastName}, School: {student.School}, Gender: {student.Gender}, Status: {student.Status ?? "not recorded"}"

            : "Student not found.";
    }

    // Retrieves students whose gender matches the specified value.
    public async Task<string> GetStudentsByGenderAsync(string gender) {
        var students = await _dbContext.Set<Student>().Where(s => s.Gender == gender).ToListAsync();

        if (students.Count == 0)
            return "No students found.";

        var result = new StringBuilder();

        foreach (var student in students) {
            result.AppendLine($"Student {student.StudentId}: {student.FirstName} {student.LastName}, School: {student.School}, Gender: {student.Gender}, Status: {student.Status ?? "not recorded"}");
        }
        return result.ToString();
    }

    // Retrieves students enrolled at the specified school.
    public async Task<string> GetStudentsBySchoolAsync(string school) {
        var students = await _dbContext.Set<Student>().Where(s => s.School == school).ToListAsync();

        if (students.Count == 0)
            return "No students found.";

        var result = new StringBuilder();

        foreach (var student in students) {
            result.AppendLine($"Student {student.StudentId}: {student.FirstName} {student.LastName}, School: {student.School}, Gender: {student.Gender}, Status: {student.Status ?? "not recorded"}");
        }
        return result.ToString();
    }

    // Retrieves all students with their birth date and calculated age.
    public async Task<string> GetStudentsByAgeAsync() {
        var students = await _dbContext.Set<Student>().ToListAsync();

        if (students.Count == 0)
            return "No students found.";

        var result = new StringBuilder();

        foreach (var student in students) {
            var today = DateOnly.FromDateTime(DateTime.Today);

            var age = student.DateOfBirth is { } dateOfBirth
                ? today.Year - dateOfBirth.Year - (today < dateOfBirth.AddYears(today.Year - dateOfBirth.Year) ? 1 : 0)
                : (int?)null;

            result.AppendLine($"Student {student.StudentId}: {student.FirstName} {student.LastName}, School: {student.School}, Gender: {student.Gender}, Born: {student.DateOfBirth?.ToString("yyyy-MM-dd") ?? "not recorded"}, Age: {age?.ToString() ?? "not recorded"}");
        }
        return result.ToString();
    }

    // Retrieves details for every student in the database.
    public async Task<string> GetAllStudentsAsync() {
        var students = await _dbContext.Set<Student>().ToListAsync();

        if (students.Count == 0)
            return "No students found.";

        var result = new StringBuilder();

        foreach (var student in students) {
            result.AppendLine($"Student {student.StudentId}: {student.FirstName} {student.LastName}, School: {student.School}, Gender: {student.Gender}, Status: {student.Status ?? "not recorded"}");
        }
        return result.ToString();
    }

    // Initiates the withdrawal process for a student.
    public async Task<string> ProcessWithdrawalAsync(int studentId, string reason) {
        var student = await _dbContext.Set<Student>().FindAsync(studentId);

        if (student == null)
            return "Student not found.";

        // Record the withdrawal state on the student until a formal workflow is added.
        student.Status = "Withdrawal Initiated";

        await _dbContext.SaveChangesAsync();

        return $"Withdrawal initiated for student {studentId}.";
    }
}
