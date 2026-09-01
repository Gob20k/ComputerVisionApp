using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace ComputerVisionApp.Models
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
        public string Caption { get; set; }
        public double Confidence { get; set; }
        public List<string> DenseCaptions { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public List<string> Objects { get; set; } = new();

        public string BlobUrl { get; set; }
        public string FileName { get; set; }
        public string ContentType { get; set; }
        public long FileSizeBytes { get; set; }
        public DateTime UploadedAtUtc { get; set; }

        public bool WasCacheHit { get; set; }
    }

    // One item in the History/Gallery view — rebuilt from blob metadata, no DB involved
    public class GalleryItemViewModel
    {
        public string BlobName { get; set; }
        public string ImageUrl { get; set; }
        public string Caption { get; set; }
        public double Confidence { get; set; }
        public List<string> Tags { get; set; } = new();
        public List<string> Objects { get; set; } = new();
        public string OriginalFileName { get; set; }
        public DateTime UploadedAtUtc { get; set; }
        public long SizeBytes { get; set; }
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