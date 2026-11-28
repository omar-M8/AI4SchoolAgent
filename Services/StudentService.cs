using AI4SchoolAgent.Data;
using AI4SchoolAgent.Models;
using Microsoft.EntityFrameworkCore;

namespace AI4SchoolAgent.Services;

// CRUD operations for students. Each call uses its own short-lived context.
public class StudentService {
  private readonly IDbContextFactory<SchoolDbContext> _dbFactory;

  public StudentService(IDbContextFactory<SchoolDbContext> dbFactory) {
    _dbFactory = dbFactory;
  }

  public async Task<List<Student>> GetAllAsync() {
    await using var db = await _dbFactory.CreateDbContextAsync();
    return await db.Students.AsNoTracking().OrderBy(s => s.StudentId).ToListAsync();
  }

  public async Task<Student> CreateAsync(Student student) {
    await using var db = await _dbFactory.CreateDbContextAsync();
    student.StudentId = 0; // SQLite assigns the ID.
    db.Students.Add(student);
    await db.SaveChangesAsync();
    return student;
  }

  // Returns false when the student no longer exists.
  public async Task<bool> UpdateAsync(Student student) {
    await using var db = await _dbFactory.CreateDbContextAsync();
    var existing = await db.Students.FindAsync(student.StudentId);
    if (existing is null)
      return false;
    db.Entry(existing).CurrentValues.SetValues(student);
    await db.SaveChangesAsync();
    return true;
  }

  // Returns false when the student no longer exists.
  public async Task<bool> DeleteAsync(int studentId) {
    await using var db = await _dbFactory.CreateDbContextAsync();
    return await db.Students.Where(s => s.StudentId == studentId).ExecuteDeleteAsync() > 0;
  }
}
