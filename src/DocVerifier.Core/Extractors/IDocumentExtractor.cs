using System.Security.Cryptography;
using DocVerifier.Core.Models;

namespace DocVerifier.Core.Extractors;

public interface IDocumentExtractor
{
    string FormatName { get; }

    IReadOnlyCollection<string> Extensions { get; }

    bool CanExtract(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    NormalizedDocument Extract(string relativePath, byte[] bytes);
}

public sealed class ExtractorRegistry
{
    private readonly IReadOnlyList<IDocumentExtractor> _extractors;

    public ExtractorRegistry(IEnumerable<IDocumentExtractor>? extractors = null)
    {
        _extractors = extractors?.ToList() ??
        [
            new WordExtractor(),
            new ExcelExtractor(),
            new PowerPointExtractor(),
            new TextExtractor(),
        ];
    }

    public IDocumentExtractor? Find(string path) =>
        _extractors.FirstOrDefault(e => e.CanExtract(path));

    public NormalizedDocument ExtractOrBinary(string relativePath, byte[] bytes)
    {
        var extractor = Find(relativePath);
        if (extractor is not null)
        {
            return extractor.Extract(relativePath, bytes);
        }

        return new NormalizedDocument
        {
            Format = "Binary",
            RelativePath = relativePath,
            FileSha256 = ComputeSha256(bytes),
            FileSizeBytes = bytes.LongLength,
        };
    }

    internal static string ComputeSha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
