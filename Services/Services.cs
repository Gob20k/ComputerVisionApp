using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using VisionAnalyzer.Models;

namespace VisionAnalyzer.Services
{
    // ───────────────────────────── AI ANALYSIS ─────────────────────────────

    public interface IImageAnalysisService
    {
        Task<ImageDescriptionResult> AnalyzeImageAsync(byte[] imageBytes);
    }

    // Talks to the actual Azure Computer Vision v3.2 REST endpoint.
    // Single responsibility: turn image bytes into an AI description. Nothing else.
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

        public async Task<ImageDescriptionResult> AnalyzeImageAsync(byte[] imageBytes)
        {
            var url = $"{_endpoint}/vision/v3.2/analyze?visualFeatures=Description,Tags,Objects&language=en";

            using var content = new ByteArrayContent(imageBytes);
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

        private class AnalyzeApiResponse
        {
            public DescriptionDto Description { get; set; }
            public List<TagDto> Tags { get; set; }
            public List<ObjectDto> Objects { get; set; }
        }

        private class DescriptionDto { public List<CaptionDto> Captions { get; set; } }
        private class CaptionDto { public string Text { get; set; } public double Confidence { get; set; } }
        private class TagDto { public string Name { get; set; } public double Confidence { get; set; } }
        private class ObjectDto
        {
            [JsonPropertyName("object")]
            public string ObjectName { get; set; }
            public double Confidence { get; set; }
        }
    }

    // Decorator: wraps any IImageAnalysisService and adds caching in front of it.
    // The controller depends only on IImageAnalysisService, so it has no idea
    // this caching layer even exists — that's the whole point of the pattern.
    public class CachedImageAnalysisService : IImageAnalysisService
    {
        private readonly IImageAnalysisService _inner;
        private readonly IMemoryCache _cache;
        private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(24);

        public CachedImageAnalysisService(IImageAnalysisService inner, IMemoryCache cache)
        {
            _inner = inner;
            _cache = cache;
        }

        public async Task<ImageDescriptionResult> AnalyzeImageAsync(byte[] imageBytes)
        {
            string cacheKey = ComputeCacheKey(imageBytes);

            if (_cache.TryGetValue(cacheKey, out ImageDescriptionResult cached))
                return Clone(cached, wasCacheHit: true);

            var freshResult = await _inner.AnalyzeImageAsync(imageBytes);

            _cache.Set(cacheKey, freshResult, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = CacheDuration
            });

            return Clone(freshResult, wasCacheHit: false);
        }

        // Identical images (same bytes) always hash to the same key, so a
        // re-uploaded photo skips the paid API call entirely on the 2nd try.
        private static string ComputeCacheKey(byte[] imageBytes)
        {
            byte[] hash = SHA256.HashData(imageBytes);
            return "vision:" + Convert.ToHexString(hash);
        }

        // Always return a fresh copy — never hand back the exact cached instance,
        // since the controller will mutate it with per-upload metadata afterward
        // (blob URL, filename, timestamp), which must NOT leak into the cache.
        private static ImageDescriptionResult Clone(ImageDescriptionResult source, bool wasCacheHit)
        {
            return new ImageDescriptionResult
            {
                Caption = source.Caption,
                Confidence = source.Confidence,
                DenseCaptions = new List<string>(source.DenseCaptions),
                Tags = new List<string>(source.Tags),
                Objects = new List<string>(source.Objects),
                WasCacheHit = wasCacheHit
            };
        }
    }

    // ───────────────────────────── BLOB STORAGE ─────────────────────────────

    public interface IImageStorageService
    {
        Task<BlobUploadResult> UploadImageAsync(byte[] imageBytes, string fileName, string contentType);
    }

    public class AzureBlobStorageService : IImageStorageService
    {
        private readonly BlobContainerClient _containerClient;

        public AzureBlobStorageService(IOptions<BlobStorageSettings> options)
        {
            var settings = options.Value;

            if (string.IsNullOrWhiteSpace(settings.ConnectionString))
                throw new InvalidOperationException("Blob Storage connection string is not configured in appsettings.");

            var serviceClient = new BlobServiceClient(settings.ConnectionString);
            _containerClient = serviceClient.GetBlobContainerClient(settings.ContainerName);
            _containerClient.CreateIfNotExists(PublicAccessType.None);
        }

        public async Task<BlobUploadResult> UploadImageAsync(byte[] imageBytes, string fileName, string contentType)
        {
            try
            {
                var extension = Path.GetExtension(fileName);
                var uniqueBlobName = $"{Guid.NewGuid()}{extension}";
                var blobClient = _containerClient.GetBlobClient(uniqueBlobName);

                using var stream = new MemoryStream(imageBytes);
                await blobClient.UploadAsync(stream, new BlobHttpHeaders { ContentType = contentType });

                return new BlobUploadResult
                {
                    Success = true,
                    BlobName = uniqueBlobName,
                    BlobUrl = GenerateSasUrl(blobClient)
                };
            }
            catch (Exception ex)
            {
                return new BlobUploadResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        private static string GenerateSasUrl(BlobClient blobClient)
        {
            if (!blobClient.CanGenerateSasUri)
                return blobClient.Uri.ToString();

            var sasBuilder = new BlobSasBuilder
            {
                BlobContainerName = blobClient.BlobContainerName,
                BlobName = blobClient.Name,
                Resource = "b",
                ExpiresOn = DateTimeOffset.UtcNow.AddHours(2)
            };
            sasBuilder.SetPermissions(BlobSasPermissions.Read);

            return blobClient.GenerateSasUri(sasBuilder).ToString();
        }
    }
}