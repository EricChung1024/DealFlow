using System.Text.Json;
using DealFlow.Application.Abstractions;
using DealFlow.Application.Config;
using DealFlow.Application.Extraction;

namespace DealFlow.Infrastructure.Materials;

/// <summary>
/// 讀預先整理好的需求單草稿（data/extracted/{試用客戶}.json）。
/// 這是 AI 整理步驟的結果；之後接上 Claude API 時，換成即時整理的實作即可，其餘流程不變。
/// 草稿一律要業務在畫面上按「確認需求單」才能拿去算錢（逐字稿 [03:35]）。
/// </summary>
public class CachedExtractor(string dataRoot) : IExtractor
{
    public string Name => "預存整理結果";
    readonly Dictionary<string, Dictionary<string, ExtractionResult>> _cache = new();
    static readonly JsonSerializerOptions Opt = new() { PropertyNameCaseInsensitive = true };

    public Task<ExtractionResult?> ExtractAsync(RawMaterial material, IndustryConfig config, CancellationToken ct = default)
    {
        if (!_cache.TryGetValue(material.CompanyName, out var map))
        {
            var path = Path.Combine(dataRoot, "extracted", material.CompanyName + ".json");
            map = File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, ExtractionResult>>(File.ReadAllText(path), Opt) ?? new()
                : new();
            _cache[material.CompanyName] = map;
        }
        map.TryGetValue(material.FileName, out var r);
        if (r is not null)
        {
            // 只保留這個產業設定檔有的欄位：換設定檔時不會混進別的產業欄位
            var allowed = config.Fields.Select(f => f.Code).ToHashSet();
            r.Fields = r.Fields.Where(kv => allowed.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        }
        return Task.FromResult(r);
    }
}
