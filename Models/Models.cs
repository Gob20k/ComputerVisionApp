using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace VisionAnalyzer.Models
{
    public class ImageAnalysisPageViewModel
    {
        [Display(Name = "Select an image")]
        public IFormFile ImageFile { get; set; }

        [ValidateNever]
        public ImageDescriptionResult? Result { get; set; }
    }

    public class ImageDescriptionResult
    {
        // AI analysis output — this part is what gets cached
        public string Caption { get; set; }
        public double Confidence { get; set; }
        public List<string> DenseCaptions { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public List<string> Objects { get; set; } = new();

        // Storage + file metadata — always fresh per upload, never cached
        public string BlobUrl { get; set; }
        public string FileName { get; set; }
        public string ContentType { get; set; }
        public long FileSizeBytes { get; set; }
        public DateTime UploadedAtUtc { get; set; }

        // Lets the UI show whether this result came from the API or the cache
        public bool WasCacheHit { get; set; }
    }

    public class ComputerVisionSettings
    {
        public string Endpoint { get; set; }
        public string Key { get; set; }
    }

    public class BlobStorageSettings
    {
        public string ConnectionString { get; set; }
        public string ContainerName { get; set; } = "uploaded-images";
    }

    public class BlobUploadResult
    {
        public bool Success { get; set; }
        public string BlobName { get; set; }
        public string BlobUrl { get; set; }
        public string ErrorMessage { get; set; }
    }
}