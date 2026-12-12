using System.Collections.Generic;

namespace SingBoxConfigGUI.Models;

internal static class RuleFields
{
    public static readonly string[] ConditionFields =
    [
        "domain", "domain_suffix", "domain_keyword", "domain_regex",
        "ip_cidr", "source_ip_cidr",
        "port", "port_range", "source_port", "source_port_range",
        "process_name", "process_path", "process_path_regex",
        "network", "query_type",
        "package_name", "package_name_regex",
        "network_type", "wifi_ssid", "wifi_bssid",
    ];

    public static readonly Dictionary<string, string> ConditionTooltips = new()
    {
        ["domain"] = "完全匹配域名 (如: google.com)",
        ["domain_suffix"] = "域名后缀匹配 (如: .google.com)",
        ["domain_keyword"] = "域名关键词匹配 (如: google)",
        ["domain_regex"] = "域名正则匹配",
        ["ip_cidr"] = "目标 IP CIDR 匹配 (如: 10.0.0.0/8)",
        ["source_ip_cidr"] = "来源 IP CIDR 匹配",
        ["port"] = "目标端口 (整数, 逗号分隔)",
        ["port_range"] = "目标端口范围 (如: 1000:2000)",
        ["source_port"] = "来源端口 (整数, 逗号分隔)",
        ["source_port_range"] = "来源端口范围 (如: 1000:2000)",
        ["process_name"] = "进程名 (如: chrome.exe)",
        ["process_path"] = "进程路径",
        ["process_path_regex"] = "进程路径正则匹配",
        ["network"] = "网络协议: tcp, udp",
        ["query_type"] = "DNS 查询类型: A, AAAA, CNAME 等",
        ["package_name"] = "Android 包名",
        ["package_name_regex"] = "Android 包名正则",
        ["network_type"] = "网络类型: wifi, cellular 等",
        ["wifi_ssid"] = "WiFi SSID 名称",
        ["wifi_bssid"] = "WiFi BSSID 地址",
    };

    public static readonly HashSet<string> IntArrayFields = ["port", "source_port"];
}
