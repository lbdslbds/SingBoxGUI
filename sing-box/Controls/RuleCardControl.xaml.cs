using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Models;

namespace SingBoxConfigGUI.Controls;

public sealed partial class RuleCardControl : UserControl
{
    public event EventHandler<RuleCardControl>? RemoveRequested;

    private readonly List<ConditionRowControl> _conditionRows = [];
    private readonly List<RuleCardControl> _subRuleCards = [];

    public RuleCardControl()
    {
        this.InitializeComponent();
        TxtAdvJson.PlaceholderText = "{\"domain_suffix\": [\".google.com\"], \"port\": [443]}";
        // 默认添加一个空条件行
        AddCondition();
    }

    /// <summary>
    /// 从数据加载规则
    /// </summary>
    public void LoadData(JsonObject data)
    {
        var type = data["type"]?.GetValue<string>() ?? "default";
        if (type == "logical")
        {
            CmbType.SelectedIndex = 1; // logical
            var mode = data["mode"]?.GetValue<string>() ?? "and";
            CmbMode.SelectedIndex = mode == "or" ? 1 : 0;
            SwInvert.IsOn = data["invert"]?.GetValue<bool>() ?? false;

            if (data["rules"] is JsonArray subRulesArr)
            {
                foreach (var sr in subRulesArr)
                {
                    if (sr is JsonObject subObj)
                        AddSubRule(subObj);
                }
            }
        }
        else
        {
            CmbType.SelectedIndex = 0; // default
            SwInvert.IsOn = data["invert"]?.GetValue<bool>() ?? false;
            LoadDefaultConditions(data);
        }
    }

    private void LoadDefaultConditions(JsonObject data)
    {
        // 清空现有条件
        ClearConditions();

        bool loadedAny = false;
        foreach (var field in RuleFields.ConditionFields)
        {
            if (data.ContainsKey(field))
            {
                var row = AddCondition();
                row.LoadData(field, data[field]!);
                loadedAny = true;
            }
        }
        if (!loadedAny)
        {
            AddCondition();
        }
        UpdateConditionDeleteVisibility();
    }

    /// <summary>
    /// 收集此规则的 JSON 数据
    /// </summary>
    public JsonObject CollectRule()
    {
        var typeItem = CmbType.SelectedItem as ComboBoxItem;
        var type = typeItem?.Content?.ToString() ?? "default";

        if (type.StartsWith("logical", StringComparison.OrdinalIgnoreCase))
        {
            var subRules = new List<JsonObject>();
            for (int i = 0; i < _subRuleCards.Count; i++)
            {
                try
                {
                    subRules.Add(_subRuleCards[i].CollectRule());
                }
                catch (FormatException ex)
                {
                    throw new FormatException($"子规则 {i + 1}: {ex.Message}", ex);
                }
            }

            var modeItem = CmbMode.SelectedItem as ComboBoxItem;
            var mode = modeItem?.Content?.ToString()?.StartsWith("or", StringComparison.OrdinalIgnoreCase) == true ? "or" : "and";
            return RuleSetBuilder.CollectLogicalRule(mode, subRules, SwInvert.IsOn);
        }
        else
        {
            // 高级编辑启用时，只使用其中的 JSON。
            if (AdvEditContainer.Visibility == Visibility.Visible)
            {
                return RuleInputValidation.ParseAdvancedRule(TxtAdvJson.Text);
            }
            return CollectDefaultRule();
        }
    }

    private JsonObject CollectDefaultRule()
    {
        var conditions = new List<(string field, List<JsonNode> values)>();
        foreach (var row in _conditionRows)
        {
            var (field, values) = row.GetData();
            if (values.Count > 0)
                conditions.Add((field, values));
        }
        return RuleSetBuilder.CollectDefaultRule(conditions, SwInvert.IsOn);
    }

    // ---- 条件行管理 ----

    private ConditionRowControl AddCondition(JsonObject? data = null)
    {
        var row = new ConditionRowControl();
        row.RemoveRequested += (s, r) => RemoveCondition(r);
        _conditionRows.Add(row);
        ConditionsPanel.Children.Add(row);
        UpdateConditionDeleteVisibility();
        return row;
    }

    private void RemoveCondition(ConditionRowControl row)
    {
        if (_conditionRows.Contains(row))
        {
            _conditionRows.Remove(row);
            ConditionsPanel.Children.Remove(row);
            UpdateConditionDeleteVisibility();
        }
    }

    private void ClearConditions()
    {
        _conditionRows.Clear();
        ConditionsPanel.Children.Clear();
    }

    private void UpdateConditionDeleteVisibility()
    {
        for (int i = 0; i < _conditionRows.Count; i++)
        {
            _conditionRows[i].IsDeleteVisible = _conditionRows.Count > 1;
        }
    }

    // ---- 子规则管理 (logical mode) ----

    private RuleCardControl AddSubRule(JsonObject? data = null)
    {
        var sub = new RuleCardControl();
        sub.RemoveRequested += (s, r) => RemoveSubRule(r);
        if (data != null) sub.LoadData(data);
        _subRuleCards.Add(sub);
        SubRulesPanel.Children.Add(sub);
        return sub;
    }

    private void RemoveSubRule(RuleCardControl sub)
    {
        if (_subRuleCards.Contains(sub))
        {
            _subRuleCards.Remove(sub);
            SubRulesPanel.Children.Remove(sub);
        }
    }

    // ---- 事件处理 ----

    private void CmbType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbType?.SelectedItem is not ComboBoxItem item) return;
        var isLogical = item.Content?.ToString()?.StartsWith("logical", StringComparison.OrdinalIgnoreCase) == true;

        if (DefaultContainer != null) DefaultContainer.Visibility = isLogical ? Visibility.Collapsed : Visibility.Visible;
        if (LogicalContainer != null) LogicalContainer.Visibility = isLogical ? Visibility.Visible : Visibility.Collapsed;
        if (LblMode != null) LblMode.Visibility = isLogical ? Visibility.Visible : Visibility.Collapsed;
        if (CmbMode != null) CmbMode.Visibility = isLogical ? Visibility.Visible : Visibility.Collapsed;
        if (AdvRow != null) AdvRow.Visibility = isLogical ? Visibility.Collapsed : Visibility.Visible;
        if (isLogical && AdvEditContainer != null)
            AdvEditContainer.Visibility = Visibility.Collapsed;
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        RemoveRequested?.Invoke(this, this);
    }

    private void BtnAddCondition_Click(object sender, RoutedEventArgs e)
    {
        AddCondition();
    }

    private void BtnAddSubRule_Click(object sender, RoutedEventArgs e)
    {
        AddSubRule();
    }

    private async void BtnToggleAdv_Click(object sender, RoutedEventArgs e)
    {
        var vis = AdvEditContainer.Visibility == Visibility.Visible;
        try
        {
            if (!vis)
                SyncToAdvJson();
            AdvEditContainer.Visibility = vis ? Visibility.Collapsed : Visibility.Visible;
            TxtToggleAdv.Text = vis ? "高级编辑 (JSON)" : "收起高级编辑";
        }
        catch (Exception ex)
        {
            await JsonPreviewHelper.ShowError(XamlRoot, "无法生成高级 JSON", ex.Message);
        }
    }

    private async void BtnApplyJson_Click(object sender, RoutedEventArgs e)
    {
        var text = TxtAdvJson.Text.Trim();
        try
        {
            var data = RuleInputValidation.ParseAdvancedRule(text);
            var invert = data["invert"]?.GetValue<bool>() ?? false;
            LoadDefaultConditions(data);
            SwInvert.IsOn = invert;
        }
        catch (Exception ex)
        {
            await JsonPreviewHelper.ShowError(XamlRoot, "无法应用高级 JSON", ex.Message);
        }
    }

    private async void BtnSyncToAdv_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SyncToAdvJson();
        }
        catch (Exception ex)
        {
            await JsonPreviewHelper.ShowError(XamlRoot, "无法同步高级 JSON", ex.Message);
        }
    }

    private void SyncToAdvJson()
    {
        var rule = CollectDefaultRule();
        TxtAdvJson.Text = rule.ToPrettyString();
    }
}
