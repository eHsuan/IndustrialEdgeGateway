using System;

namespace IndustrialEdgeGateway.Domain.Mqtt;

/// <summary>
/// EAP MQTT Topic 的範本工具。實際的範本字串（含 {machineId} 佔位符）存在 TopicSettings，
/// 可在 UI 上編輯；這裡只負責「套用範本」與「從實際 topic 反推 machineId」，不寫死任何規則，
/// 讓使用者可以自由調整字面字與佔位符位置。站點（site）不是佔位符，要改的話直接在範本裡改字面字。
/// </summary>
public static class EapTopics
{
    public const string DefaultReportTemplate = "factory/LOCAL/machine/{machineId}/Report";
    public const string DefaultCommandTemplate = "factory/LOCAL/machine/{machineId}/Command";

    /// <summary>把範本裡的 {machineId} 佔位符換成實際值，組出要發送/訂閱的 Topic</summary>
    public static string Build(string template, string? machineId = null) =>
        machineId != null ? template.Replace("{machineId}", machineId) : template;

    /// <summary>把範本的 {machineId} 換成 MQTT 通配字元 '+'，用於訂閱所有機台</summary>
    public static string BuildWildcard(string template) => Build(template, "+");

    /// <summary>
    /// 用範本比對實際收到的 topic 是否相符，並取出 {machineId} 對應的值。
    /// 範本裡的 {machineId} 可以在任何欄位位置，不要求固定的 topic 結構。
    /// </summary>
    public static bool TryExtractMachineId(string template, string actualTopic, out string machineId)
    {
        machineId = string.Empty;

        var templateSegments = template.Split('/');
        var actualSegments = actualTopic.Split('/');
        if (templateSegments.Length != actualSegments.Length) return false;

        for (int i = 0; i < templateSegments.Length; i++)
        {
            if (templateSegments[i] == "{machineId}")
            {
                machineId = actualSegments[i];
            }
            else if (!string.Equals(templateSegments[i], actualSegments[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return !string.IsNullOrEmpty(machineId);
    }
}
