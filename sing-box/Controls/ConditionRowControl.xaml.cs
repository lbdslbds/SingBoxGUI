using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Models;

namespace SingBoxConfigGUI.Controls;

public sealed partial class ConditionRowControl : UserControl
{
    public event EventHandler<ConditionRowControl>? RemoveRequested;

    public ConditionRowControl()
    {
        this.InitializeComponent();
        foreach (var f in RuleFields.ConditionFields)
            CmbField.Items.Add(f);
        if (CmbField.Items.Count > 0)
            CmbField.SelectedIndex = 0;
    }

    public bool IsDeleteVisible
    {
        get => BtnDelete.Visibility == Visibility.Visible;
        set => BtnDelete.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// 加载数据 (field, value)
    /// </summary>
    public void LoadData(string field, object value)
    {
        if (RuleFields.ConditionFields.Contains(field))
        {
            CmbField.SelectedItem = field;
        }
        if (value is JsonArray arr)
        {
            TxtValue.Text = string.Join(", ", arr.Select(v => v?.ToString() ?? ""));
        }
        else if (value is IEnumerable<string> list)
        {
            TxtValue.Text = string.Join(", ", list);
        }
        else
        {
            TxtValue.Text = value?.ToString() ?? "";
        }
        UpdateCountBadge();
    }

    /// <summary>
    /// 获取数据: (字段名, 值列表)
    /// </summary>
    public (string Field, List<JsonNode> Values) GetData()
    {
        var field = CmbField.SelectedItem?.ToString() ?? "domain";
        var raw = TxtValue.Text.Trim();
        var values = new List<JsonNode>();

        if (!string.IsNullOrEmpty(raw))
        {
            // 兼容逗号、分号、换行符的批量拆分
            var parts = raw.Split(['\r', '\n', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (RuleFields.IntArrayFields.Contains(field))
            {
                foreach (var p in parts)
                {
                    values.Add(JsonFormatHelper.IntNode(RuleInputValidation.ParsePort(field, p)));
                }
            }
            else
            {
                foreach (var p in parts)
                    values.Add(JsonFormatHelper.StringNode(p));
            }
        }

        return (field, values);
    }

    private void TxtValue_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateCountBadge();
    }

    private void UpdateCountBadge()
    {
        if (LblCount == null || TxtValue == null) return;
        var raw = TxtValue.Text.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            LblCount.Text = "";
            return;
        }
        var parts = raw.Split(['\r', '\n', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        LblCount.Text = parts.Length > 1 ? $"{parts.Length} 项" : "";
    }

    private void CmbField_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TxtValue == null) return;
        var field = CmbField?.SelectedItem?.ToString() ?? "";
        if (RuleFields.ConditionTooltips.TryGetValue(field, out var tip))
            ToolTipService.SetToolTip(TxtValue, tip);

        if (RuleFields.IntArrayFields.Contains(field))
            TxtValue.PlaceholderText = "端口号 (多个可换行或逗号分隔，如: 80, 443)";
        else if (field == "network")
            TxtValue.PlaceholderText = "tcp, udp";
        else
            TxtValue.PlaceholderText = "值 (可批量粘贴多行或逗号分隔内容)";
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        RemoveRequested?.Invoke(this, this);
    }
}
