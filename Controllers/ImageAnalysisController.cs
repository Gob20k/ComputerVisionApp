using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using VisionAnalyzer.Models;
using VisionAnalyzer.Services;

namespace VisionAnalyzer.Controllers
{
    public class ImageAnalysisController : Controller
    {
        private readonly IImageAnalysisService _visionService;

        private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };
        private const long MaxFileSizeBytes = 5 * 1024 * 1024; // 5MB

        // Depends on the interface, not the concrete class — this is the reusability win
        public ImageAnalysisController(IImageAnalysisService visionService)
        {
            _visionService = visionService;
        }

        [HttpGet]
        public IActionResult Index()
        {
            return View(new ImageAnalysisPageViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Index(ImageAnalysisPageViewModel model)
        {
            if (model.ImageFile == null || model.ImageFile.Length == 0)
            {
                ModelState.AddModelError("ImageFile", "Please select an image to upload.");
                return View(model);
            }

            var extension = Path.GetExtension(model.ImageFile.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(extension))
            {
                ModelState.AddModelError("ImageFile", "Only JPG, PNG, BMP or GIF files are allowed.");
                return View(model);
            }

            if (model.ImageFile.Length > MaxFileSizeBytes)
            {
                ModelState.AddModelError("ImageFile", "File size must be under 5MB.");
                return View(model);
            }

            try
            {
                byte[] imageBytes;
                using (var ms = new MemoryStream())
                {
                    await model.ImageFile.CopyToAsync(ms);
                    imageBytes = ms.ToArray();
                }

                using var analysisStream = new MemoryStream(imageBytes);
                var result = await _visionService.AnalyzeImageAsync(analysisStream);

                result.ImageBase64 = Convert.ToBase64String(imageBytes);
                result.ImageContentType = model.ImageFile.ContentType;

                model.Result = result;
                return View(model);
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, $"Analysis failed: {ex.Message}");
                return View(model);
            }
        }
    }
}