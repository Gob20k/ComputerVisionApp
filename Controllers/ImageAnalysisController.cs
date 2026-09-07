using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using ComputerVisionApp.Models;
using ComputerVisionApp.Services;

namespace ComputerVisionApp.Controllers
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

                // Analyze first so the caption/tags can be embedded as blob metadata in one upload
                var result = await _visionService.AnalyzeImageAsync(imageBytes);

                var metadata = new Dictionary<string, string>
                {
                    ["Caption"] = result.Caption ?? string.Empty,
                    ["Confidence"] = result.Confidence.ToString("F4"),
                    ["Tags"] = string.Join("|", result.Tags),
                    ["Objects"] = string.Join("|", result.Objects),
                    ["OriginalFileName"] = model.ImageFile.FileName,
                    ["UploadedAtUtc"] = DateTime.UtcNow.ToString("o")
                };

                var uploadResult = await _storageService.UploadImageAsync(
                    imageBytes, model.ImageFile.FileName, model.ImageFile.ContentType, metadata);

                if (!uploadResult.Success)
                {
                    ModelState.AddModelError(string.Empty, $"Image upload failed: {uploadResult.ErrorMessage}");
                    return View(model);
                }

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
        [HttpGet]
        public async Task<IActionResult> Details(string blobName)
        {
            var item = await _storageService.GetImageAsync(blobName);
            if (item == null)
            {
                TempData["ErrorMessage"] = "Image not found.";
                return RedirectToAction("History");
            }
            return View(item);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReAnalyze(string blobName)
        {
            var imageBytes = await _storageService.DownloadImageBytesAsync(blobName);
            if (imageBytes == null)
            {
                TempData["ErrorMessage"] = "Image not found.";
                return RedirectToAction("History");
            }

            // Same bytes → same SHA-256 cache key → this will be a cache hit
            var result = await _visionService.AnalyzeImageAsync(imageBytes);
            await _storageService.UpdateAnalysisMetadataAsync(blobName, result);

            TempData["SuccessMessage"] = result.WasCacheHit
                ? "Re-analysis complete — served instantly from cache."
                : "Re-analysis complete — fresh AI call made.";

            return RedirectToAction("Details", new { blobName });
        }

        [HttpGet]
        public async Task<IActionResult> History()
        {
            var images = await _storageService.ListImagesAsync();
            return View(images);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteImage(string blobName)
        {
            var deleted = await _storageService.DeleteImageAsync(blobName);
            TempData[deleted ? "SuccessMessage" : "ErrorMessage"] =
                deleted ? "Image deleted successfully." : "Could not find that image to delete.";
            return RedirectToAction("History");
        }

        [HttpGet]
        public IActionResult Error()
        {
            return View();
        }
    }
}