using AI4SchoolAgent.Data;
using AI4SchoolAgent.Services;
using Microsoft.EntityFrameworkCore;
using AI4SchoolAgent.Components;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Register school DB context and configure it to use SQLite connection string.
builder.Services.AddDbContextFactory<SchoolDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection"))
);
builder.Services.AddSingleton<CopilotClientFactory>();
// Register AgentService with a scoped lifetime.
builder.Services.AddScoped<AgentService>();
builder.Services.AddScoped<StudentService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

using (var scope = app.Services.CreateScope()) {
   var context = scope.ServiceProvider.GetRequiredService<SchoolDbContext>();
   context.Database.Migrate();
}

app.Run();
