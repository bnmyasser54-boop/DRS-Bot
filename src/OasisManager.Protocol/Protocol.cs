using System.Text.Json;
using System.Text.Json.Serialization;

namespace OasisManager.Protocol;

public static class ProtocolInfo
{
    public const int Version = 1;
    public const int MaxFrameBytes = 64 * 1024;
    public const int MaxQueuedEvents = 128;
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 12
    };
}

public enum ErrorCode
{
    Unauthorized, ProtocolMismatch, InvalidMessage, UnsupportedOperation,
    InvalidPayload, NotConnected, CharacterNotLoaded, IncompatibleState,
    ProfileMismatch, Timeout, Busy, InternalError
}

public enum MessageKind { Handshake, HandshakeResult, Request, Response, Event }

public sealed class Envelope
{
    public MessageKind Kind { get; set; }
    public int? ProtocolVersion { get; set; }
    public string? SessionId { get; set; }
    public string? Profile { get; set; }
    public string? Token { get; set; }
    public string? Operation { get; set; }
    public string? CorrelationId { get; set; }
    public string? Event { get; set; }
    [JsonConverter(typeof(SafeJsonElementConverter))]
    public JsonElement Payload { get; set; }
    public bool Success { get; set; }
    public ErrorCode? ErrorCode { get; set; }
    public string? Message { get; set; }
    public string[]? Capabilities { get; set; }
    public int ProcessId { get; set; }
    public DateTime? ProcessStartUtc { get; set; }
}

public sealed record SettingValue(string Key, string Type, JsonElement Value, bool Writable, string Status);

public sealed class BridgeStatus
{
    public string Profile { get; set; } = "";
    public int ProcessId { get; set; }
    public DateTime ProcessStartUtc { get; set; }
    public bool ProcessRunning { get; set; } = true;
    public bool CharacterLoaded { get; set; }
    public string? CharacterName { get; set; }
    public bool AutomationRunning { get; set; }
    public string? Botbase { get; set; }
    public bool BridgeConnected { get; set; } = true;
    public string[] Capabilities { get; set; } = [];
}

public sealed class CoverageItem
{
    public string Feature { get; set; } = "";
    public string Status { get; set; } = "Not Verified";
    public string Details { get; set; } = "";
}

public static class Operations
{
    public static readonly HashSet<string> All = new(StringComparer.Ordinal)
    {
        "system.status", "system.startAutomation", "system.stopAutomation", "system.shutdownProcess",
        "general.read", "general.update", "skills.read", "skills.update",
        "protection.read", "protection.update", "coverage.read", "logs.read"
    };
}

public static class SettingCatalog
{
    public sealed record Definition(string Key, string Type, bool Writable, double? Min = null, double? Max = null, string[]? Choices = null);

    // Every key below was traced to the exact RSBot.General/Skills/Protection View or Manager at tag 2.10.1.
    public static readonly Definition[] General =
    [
        new("RSBot.General.StartBot", "boolean", true),
        new("RSBot.General.UseReturnScroll", "boolean", true),
        new("RSBot.General.StayConnected", "boolean", true),
        new("RSBot.General.TrayWhenMinimize", "boolean", true),
        new("RSBot.General.EnableLoginDelay", "boolean", true),
        new("RSBot.General.LoginDelay", "integer", true, 0, 600),
        new("RSBot.General.EnableWaitAfterDC", "boolean", true),
        new("RSBot.General.WaitAfterDC", "integer", true, 0, 1440),
        new("RSBot.General.HideOnStartClient", "boolean", true),
        new("RSBot.General.AutoHidePendingWindow", "boolean", true),
        new("RSBot.General.PendingEnableQueueLogs", "boolean", true),
        new("RSBot.General.EnableQueueNotification", "boolean", true),
        new("RSBot.General.QueueLeft", "integer", true, 0, 100000),
        new("RSBot.SilkroadDirectory", "string", false),
        new("RSBot.SilkroadExecutable", "string", false)
    ];

    public static readonly Definition[] Skills =
    [
        new("RSBot.Skills.checkAcceptResurrection", "boolean", true),
        new("RSBot.Skills.checkLearnMastery", "boolean", true),
        new("RSBot.Skills.checkLearnMasteryBotStopped", "boolean", true),
        new("RSBot.Skills.numMasteryGap", "number", true, 0, 100),
        new("RSBot.Skills.selectedMastery", "string", false),
        new("RSBot.Skills.Imbue", "integer", false),
        new("RSBot.Skills.ResurrectionSkill", "integer", false),
        new("RSBot.Skills.TeleportSkill", "integer", false)
    ];

    public static readonly Definition[] Protection =
    [
        new("RSBot.Protection.checkUseHPPotionsPlayer", "boolean", true),
        new("RSBot.Protection.numPlayerHPPotionMin", "integer", true, 0, 100),
        new("RSBot.Protection.checkUseMPPotionsPlayer", "boolean", true),
        new("RSBot.Protection.numPlayerMPPotionMin", "integer", true, 0, 100),
        new("RSBot.Protection.checkUseUniversalPills", "boolean", true),
        new("RSBot.Protection.checkIncBotStopped", "boolean", true),
        new("RSBot.Protection.checkIncStr", "boolean", true),
        new("RSBot.Protection.checkIncInt", "boolean", true),
        new("RSBot.Protection.numIncStr", "integer", true, 0, 100000),
        new("RSBot.Protection.numIncInt", "integer", true, 0, 100000),
        new("RSBot.Protection.checkUsePetHP", "boolean", true),
        new("RSBot.Protection.numPetMinHP", "integer", true, 0, 100),
        new("RSBot.Protection.checkUseHGP", "boolean", true),
        new("RSBot.Protection.numPetMinHGP", "integer", true, 0, 100),
        new("RSBot.Protection.checkUseAbnormalStatePotion", "boolean", true),
        new("RSBot.Protection.checkAutoSummonAttackPet", "boolean", true),
        new("RSBot.Protection.checkReviveAttackPet", "boolean", true),
        new("RSBot.Protection.checkDead", "boolean", true),
        new("RSBot.Protection.numDeadTimeout", "integer", true, 0, 3600),
        new("RSBot.Protection.checkNoArrows", "boolean", true),
        new("RSBot.Protection.checkNoMPPotions", "boolean", true),
        new("RSBot.Protection.numMPPotionsLeft", "integer", true, 0, 100000),
        new("RSBot.Protection.checkNoHPPotions", "boolean", true),
        new("RSBot.Protection.numHPPotionsLeft", "integer", true, 0, 100000),
        new("RSBot.Protection.checkLevelUp", "boolean", true),
        new("RSBot.Protection.checkInventory", "boolean", true),
        new("RSBot.Protection.checkFullPetInventory", "boolean", true),
        new("RSBot.Protection.checkDurability", "boolean", true),
        new("RSBot.Protection.checkShardFatigue", "boolean", true),
        new("RSBot.Protection.numShardFatigueMinToDC", "integer", true, 0, 1440)
    ];

    public static Definition[] ForGroup(string group) => group switch
    {
        "general" => General,
        "skills" => Skills,
        "protection" => Protection,
        _ => []
    };

    public static JsonElement ValidateValue(Definition definition, JsonElement value)
    {
        bool valid = definition.Type switch
        {
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) && (!definition.Min.HasValue || n >= definition.Min) && (!definition.Max.HasValue || n <= definition.Max),
            "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && !double.IsNaN(n) && !double.IsInfinity(n) && (!definition.Min.HasValue || n >= definition.Min) && (!definition.Max.HasValue || n <= definition.Max),
            "string" => value.ValueKind == JsonValueKind.String && value.GetString()?.Length <= 4096,
            _ => false
        };
        if (!valid) throw new ProtocolViolation(ErrorCode.InvalidPayload, $"Invalid value for {definition.Key}.");
        if (definition.Choices != null && !definition.Choices.Contains(value.ToString())) throw new ProtocolViolation(ErrorCode.InvalidPayload, "Value is not in the allowlist.");
        return value;
    }
}

public sealed class ProtocolViolation(ErrorCode code, string message, Exception? innerException = null) : Exception(message, innerException)
{
    public ErrorCode Code { get; } = code;
}

public sealed class SafeJsonElementConverter : System.Text.Json.Serialization.JsonConverter<JsonElement>
{
    public override JsonElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => JsonElement.ParseValue(ref reader);
    public override void Write(Utf8JsonWriter writer, JsonElement value, JsonSerializerOptions options)
    {
        if (value.ValueKind == JsonValueKind.Undefined) writer.WriteNullValue();
        else value.WriteTo(writer);
    }
}
