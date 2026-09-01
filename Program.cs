using Microsoft.Extensions.Caching.Memory;
using ComputerVisionApp.Models;
using ComputerVisionApp.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddMemoryCache();

builder.Services.Configure<ComputerVisionSettings>(builder.Configuration.GetSection("ComputerVision"));
builder.Services.Configure<BlobStorageSettings>(builder.Configuration.GetSection("BlobStorage"));

// Concrete Vision API caller gets its own managed HttpClient
builder.Services.AddHttpClient<ComputerVisionAnalysisService>();

// The public interface resolves to the CACHING DECORATOR, which wraps the
// concrete service registered above. Nothing outside this block knows about it.
builder.Services.AddScoped<IImageAnalysisService>(sp =>
{
    var inner = sp.GetRequiredService<ComputerVisionAnalysisService>();
    var cache = sp.GetRequiredService<IMemoryCache>();
    return new CachedImageAnalysisService(inner, cache);
});

builder.Services.AddSingleton<IImageStorageService, AzureBlobStorageService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/ImageAnalysis/Error"); app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=ImageAnalysis}/{action=Index}/{id?}");

app.Run();