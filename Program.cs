using VisionAnalyzer.Models;
using VisionAnalyzer.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

// Bind the "ComputerVision" section of appsettings to a strongly-typed options class
builder.Services.Configure<ComputerVisionSettings>(
    builder.Configuration.GetSection("ComputerVision"));

// Register the service behind its interface
builder.Services.AddHttpClient<IImageAnalysisService, ComputerVisionAnalysisService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=ImageAnalysis}/{action=Index}/{id?}");

app.Run();