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
        private readonly IImageStorageService _storageService;

        private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };
        private const long MaxFileSizeBytes = 5 * 1024 * 1024;

        public ImageAnalysisController(IImageAnalysisService visionService, IImageStorageService storageService)
        {
            _visionService = visionService;
            _storageService = storageService;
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

                // Step 3 — persist to Blob Storage
                var uploadResult = await _storageService.UploadImageAsync(
                    imageBytes, model.ImageFile.FileName, model.ImageFile.ContentType);

                if (!uploadResult.Success)
                {
                    ModelState.AddModelError(string.Empty, $"Image upload failed: {uploadResult.ErrorMessage}");
                    return View(model);
                }

                // Step 4 — run through the (cached) AI analysis pipeline
                var result = await _visionService.AnalyzeImageAsync(imageBytes);

                // Step 6 — attach storage/file details for display
                result.BlobUrl = uploadResult.BlobUrl;
                result.FileName = model.ImageFile.FileName;
                result.ContentType = model.ImageFile.ContentType;
                result.FileSizeBytes = model.ImageFile.Length;
                result.UploadedAtUtc = DateTime.UtcNow;

                model.Result = result;
                return View(model);
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, $"Something went wrong: {ex.Message}");
                return View(model);
            }
        }
    }
}