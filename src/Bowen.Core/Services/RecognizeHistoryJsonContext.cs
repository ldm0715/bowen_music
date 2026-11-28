using System.Text.Json.Serialization;
using Bowen.Core.Models;

namespace Bowen.Core.Services;

/// <summary>
/// 听歌识曲历史的源生成 JSON 上下文。
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<RecognizeHistoryEntry>))]
internal sealed partial class RecognizeHistoryJsonContext : JsonSerializerContext;
