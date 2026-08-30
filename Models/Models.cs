using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace VisionAnalyzer.Models
{
    // Combined page model: holds the upload input AND the result once analysis runs
    public class ImageAnalysisPageViewModel
    {
        [Display(Name = "Select an image")]
        public IFormFile ImageFile { get; set; }

        [ValidateNever]
        public ImageDescriptionResult? Result { get; set; }
    }

    // Shape of the data we hand back to the view after calling Azure
    public class ImageDescriptionResult
    {
        public string Caption { get; set; }
        public double Confidence { get; set; }
        public List<string> DenseCaptions { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public List<string> Objects { get; set; } = new();
        public string ImageBase64 { get; set; }
        public string ImageContentType { get; set; }
    }

    // Strongly-typed options bound from the "ComputerVision" section in appsettings
    public class ComputerVisionSettings
    {
        public string Endpoint { get; set; }
        public string Key { get; set; }
    }
}