using System;
using System.Collections.Generic;
using System.Globalization;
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
using ComputerVisionApp.Models;

namespace ComputerVisionApp.Services
{
    // ───────────────────────────── AI ANALYSIS (unchanged from before) ─────────────────────────────

    public interface IImageAnalysisService
    {
        Task<ImageDescriptionResult> AnalyzeImageAsync(byte[] imageBytes);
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

        private static string ComputeCacheKey(byte[] imageBytes)
        {
            byte[] hash = SHA256.HashData(imageBytes);
            return "vision:" + Convert.ToHexString(hash);
        }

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

    // ───────────────────────────── BLOB STORAGE (extended) ─────────────────────────────

    public interface IImageStorageService
    {
        Task<BlobUploadResult> UploadImageAsync(byte[] imageBytes, string fileName, string contentType, IDictionary<string, string> metadata);
        Task<List<GalleryItemViewModel>> ListImagesAsync();
        Task<bool> DeleteImageAsync(string blobName);

       
        Task<GalleryItemViewModel> GetImageAsync(string blobName);
        Task<byte[]> DownloadImageBytesAsync(string blobName);
        Task UpdateAnalysisMetadataAsync(string blobName, ImageDescriptionResult result);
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

        public async Task<BlobUploadResult> UploadImageAsync(byte[] imageBytes, string fileName, string contentType, IDictionary<string, string> metadata)
        {
            try
            {
                var extension = Path.GetExtension(fileName);
                var uniqueBlobName = $"{Guid.NewGuid()}{extension}";
                var blobClient = _containerClient.GetBlobClient(uniqueBlobName);

                using var stream = new MemoryStream(imageBytes);
                await blobClient.UploadAsync(stream, new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders { ContentType = contentType },
                    Metadata = metadata
                });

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

        public async Task<List<GalleryItemViewModel>> ListImagesAsync()
        {
            var items = new List<GalleryItemViewModel>();

            await foreach (BlobItem blobItem in _containerClient.GetBlobsAsync(BlobTraits.Metadata))
            {
                var blobClient = _containerClient.GetBlobClient(blobItem.Name);
                var meta = blobItem.Metadata;

                items.Add(new GalleryItemViewModel
                {
                    BlobName = blobItem.Name,
                    ImageUrl = GenerateSasUrl(blobClient),
                    Caption = GetMetaValue(meta, "Caption", "(no description)"),
                    Confidence = double.TryParse(GetMetaValue(meta, "Confidence"), out var conf) ? conf : 0,
                    Tags = SplitOrEmpty(GetMetaValue(meta, "Tags")),
                    Objects = SplitOrEmpty(GetMetaValue(meta, "Objects")),
                    OriginalFileName = GetMetaValue(meta, "OriginalFileName", blobItem.Name),
                    UploadedAtUtc = DateTime.TryParse(GetMetaValue(meta, "UploadedAtUtc"), null, DateTimeStyles.RoundtripKind, out var dt)
                        ? dt
                        : (blobItem.Properties.CreatedOn?.UtcDateTime ?? DateTime.MinValue),
                    SizeBytes = blobItem.Properties.ContentLength ?? 0
                });
            }

            return items.OrderByDescending(i => i.UploadedAtUtc).ToList();
        }

        public async Task<bool> DeleteImageAsync(string blobName)
        {
            var blobClient = _containerClient.GetBlobClient(blobName);
            var response = await blobClient.DeleteIfExistsAsync();
            return response.Value;
        }

        // Manual lookup instead of the GetValueOrDefault extension — that extension only
        // binds to IReadOnlyDictionary<TKey,TValue>, but BlobItem.Metadata is typed as
        // IDictionary<TKey,TValue>, which the compiler treats as an unrelated interface.
        private static string GetMetaValue(IDictionary<string, string> meta, string key, string fallback = "")
        {
            if (meta != null && meta.TryGetValue(key, out var value))
                return value;
            return fallback;
        }
        public async Task<GalleryItemViewModel> GetImageAsync(string blobName)
        {
            var blobClient = _containerClient.GetBlobClient(blobName);
            if (!await blobClient.ExistsAsync()) return null;

            var props = await blobClient.GetPropertiesAsync();
            var meta = props.Value.Metadata;

            return new GalleryItemViewModel
            {
                BlobName = blobName,
                ImageUrl = GenerateSasUrl(blobClient),
                Caption = GetMetaValue(meta, "Caption", "(no description)"),
                Confidence = double.TryParse(GetMetaValue(meta, "Confidence"), out var conf) ? conf : 0,
                Tags = SplitOrEmpty(GetMetaValue(meta, "Tags")),
                Objects = SplitOrEmpty(GetMetaValue(meta, "Objects")),
                OriginalFileName = GetMetaValue(meta, "OriginalFileName", blobName),
                UploadedAtUtc = DateTime.TryParse(GetMetaValue(meta, "UploadedAtUtc"), null, DateTimeStyles.RoundtripKind, out var dt)
                    ? dt : props.Value.CreatedOn.UtcDateTime,
                SizeBytes = props.Value.ContentLength
            };
        }

        public async Task<byte[]> DownloadImageBytesAsync(string blobName)
        {
            var blobClient = _containerClient.GetBlobClient(blobName);
            if (!await blobClient.ExistsAsync()) return null;

            using var ms = new MemoryStream();
            await blobClient.DownloadToAsync(ms);
            return ms.ToArray();
        }

        public async Task UpdateAnalysisMetadataAsync(string blobName, ImageDescriptionResult result)
        {
            var blobClient = _containerClient.GetBlobClient(blobName);
            var props = await blobClient.GetPropertiesAsync();
            var meta = new Dictionary<string, string>(props.Value.Metadata); // preserves OriginalFileName/UploadedAtUtc

            meta["Caption"] = result.Caption ?? "";
            meta["Confidence"] = result.Confidence.ToString("F4");
            meta["Tags"] = string.Join("|", result.Tags);
            meta["Objects"] = string.Join("|", result.Objects);

            await blobClient.SetMetadataAsync(meta);
        }

        private static List<string> SplitOrEmpty(string value) =>
            string.IsNullOrWhiteSpace(value)
                ? new List<string>()
                : value.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();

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