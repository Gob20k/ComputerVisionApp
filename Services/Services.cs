using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using VisionAnalyzer.Models;

namespace VisionAnalyzer.Services
{
    public interface IImageAnalysisService
    {
        Task<ImageDescriptionResult> AnalyzeImageAsync(Stream imageStream);
    }

    public class ComputerVisionAnalysisService : IImageAnalysisService
    {
        private readonly HttpClient _httpClient;
        private readonly string _endpoint;

        public ComputerVisionAnalysisService(HttpClient httpClient, IOptions<ComputerVisionSettings> options)
        {
            var settings = options.Value;

            if (string.IsNullOrWhiteSpace(settings.Endpoint) || string.IsNullOrWhiteSpace(settings.Key))
                throw new InvalidOperationException("Computer Vision Endpoint/Key are not configured in appsettings.");

            _endpoint = settings.Endpoint.TrimEnd('/');
            _httpClient = httpClient;
            _httpClient.DefaultRequestHeaders.Add("Ocp-Apim-Subscription-Key", settings.Key);
        }

        public async Task<ImageDescriptionResult> AnalyzeImageAsync(Stream imageStream)
        {
            var url = $"{_endpoint}/vision/v3.2/analyze?visualFeatures=Description,Tags,Objects&language=en";

            using var content = new StreamContent(imageStream);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            var response = await _httpClient.PostAsync(url, content);
            var json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new Exception($"Computer Vision API error ({(int)response.StatusCode}): {json}");

            var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var parsed = JsonSerializer.Deserialize<AnalyzeApiResponse>(json, jsonOptions);

            var bestCaption = parsed?.Description?.Captions?
                .OrderByDescending(c => c.Confidence)
                .FirstOrDefault();

            return new ImageDescriptionResult
            {
                Caption = bestCaption?.Text ?? "No description could be generated.",
                Confidence = bestCaption?.Confidence ?? 0,
                DenseCaptions = parsed?.Description?.Captions?.Select(c => c.Text).ToList() ?? new(),
                Tags = parsed?.Tags?.Select(t => t.Name).ToList() ?? new(),
                Objects = parsed?.Objects?
                    .Select(o => o.ObjectName)
                    .Where(n => !string.IsNullOrEmpty(n))
                    .Distinct()
                    .ToList() ?? new()
            };
        }

        // Private DTOs matching the v3.2 "analyze" JSON response shape — implementation detail,
        // kept out of Models.cs since these aren't view-facing.
        private class AnalyzeApiResponse
        {
            public DescriptionDto Description { get; set; }
            public List<TagDto> Tags { get; set; }
            public List<ObjectDto> Objects { get; set; }
        }

        private class DescriptionDto
        {
            public List<CaptionDto> Captions { get; set; }
        }

        private class CaptionDto
        {
            public string Text { get; set; }
            public double Confidence { get; set; }
        }

        private class TagDto
        {
            public string Name { get; set; }
            public double Confidence { get; set; }
        }

        private class ObjectDto
        {
            [JsonPropertyName("object")]
            public string ObjectName { get; set; }
            public double Confidence { get; set; }
        }
    }
}