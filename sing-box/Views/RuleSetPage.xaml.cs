using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SingBoxConfigGUI.Controls;
using SingBoxConfigGUI.Helpers;
using SingBoxConfigGUI.Models;
using Windows.ApplicationModel.DataTransfer;

namespace SingBoxConfigGUI.Views;

public sealed partial class RuleSetPage : Page
{
    private readonly string _rulesetDir;
    private readonly List<RuleCardControl> _ruleCards = [];

    public RuleSetPage()
    {
        this.InitializeComponent();
        _rulesetDir = FileHelper.GetRuleSetDir();
        AddRule(); // 默认添加一条空规则
        RefreshRepoList();
    }

    // ============================================================
    //  视图导航切换 (Segmented View Switching)
    // ============================================================
    private void TabButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton clicked) return;

        BtnTabWorkbench.IsChecked = clicked == BtnTabWorkbench;
        BtnTabCompiler.IsChecked = clicked == BtnTabCompiler;
        BtnTabRepository.IsChecked = clicked == BtnTabRepository;

        ViewWorkbench.Visibility = BtnTabWorkbench.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewCompiler.Visibility = BtnTabCompiler.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ViewRepository.Visibility = BtnTabRepository.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

        if (BtnTabRepository.IsChecked == true)
        {
            RefreshRepoList();
        }
        else if (BtnTabCompiler.IsChecked == true && string.IsNullOrWhiteSpace(TxtCompilerJson.Text))
        {
            CompilerSyncFromWorkbench_Click(this, new RoutedEventArgs());
        }
    }

    // ============================================================
    //  工作台规则管理 (Workbench Rules Management)
    // ============================================================
    private void BtnAddRule_Click(object sender, RoutedEventArgs e) => AddRule();

    private RuleCardControl AddRule(JsonObject? data = null)
    {
        var rc = new RuleCardControl();
        rc.RemoveRequested += (s, card) => RemoveRule(card);
        if (data != null) rc.LoadData(data);
        _ruleCards.Add(rc);
        RulesCardsContainer.Children.Add(rc);
        UpdateCount();
        return rc;
    }

    private void RemoveRule(RuleCardControl rc)
    {
        if (_ruleCards.Contains(rc))
        {
            _ruleCards.Remove(rc);
            RulesCardsContainer.Children.Remove(rc);
            UpdateCount();
        }
    }

    private async void BtnClearRules_Click(object sender, RoutedEventArgs e)
    {
        if (_ruleCards.Count == 0) return;
        if (await JsonPreviewHelper.ShowConfirm(this.XamlRoot, "确认清空", $"确定清空当前工作台中的 {_ruleCards.Count} 条规则？"))
        {
            _ruleCards.Clear();
            RulesCardsContainer.Children.Clear();
            UpdateCount();
        }
    }

    private void UpdateCount()
    {
        LblRuleCount.Text = $"({_ruleCards.Count} 条规则)";
    }

    // ============================================================
    //  常用模板插入 (Templates)
    // ============================================================
    private void TemplateChinaDomains_Click(object sender, RoutedEventArgs e)
    {
        var ruleObj = new JsonObject
        {
            ["domain_suffix"] = new JsonArray(
                JsonFormatHelper.StringNode(".cn"),
                JsonFormatHelper.StringNode("baidu.com"),
                JsonFormatHelper.StringNode("qq.com"),
                JsonFormatHelper.StringNode("alipay.com"),
                JsonFormatHelper.StringNode("taobao.com"),
                JsonFormatHelper.StringNode("jd.com"),
                JsonFormatHelper.StringNode("bilibili.com"),
                JsonFormatHelper.StringNode("163.com"),
                JsonFormatHelper.StringNode("weibo.com"),
                JsonFormatHelper.StringNode("zhihu.com"))
        };
        AddRule(ruleObj);
    }

    private void TemplateAds_Click(object sender, RoutedEventArgs e)
    {
        var ruleObj = new JsonObject
        {
            ["domain_keyword"] = new JsonArray(
                JsonFormatHelper.StringNode("adservice"),
                JsonFormatHelper.StringNode("telemetry"),
                JsonFormatHelper.StringNode("analytics"),
                JsonFormatHelper.StringNode("advert"),
                JsonFormatHelper.StringNode("tracking"),
                JsonFormatHelper.StringNode("pixel"),
                JsonFormatHelper.StringNode("log-upload"))
        };
        AddRule(ruleObj);
    }

    private void TemplatePrivateIp_Click(object sender, RoutedEventArgs e)
    {
        var ruleObj = new JsonObject
        {
            ["ip_cidr"] = new JsonArray(
                JsonFormatHelper.StringNode("10.0.0.0/8"),
                JsonFormatHelper.StringNode("172.16.0.0/12"),
                JsonFormatHelper.StringNode("192.168.0.0/16"),
                JsonFormatHelper.StringNode("127.0.0.0/8"),
                JsonFormatHelper.StringNode("fd00::/8"),
                JsonFormatHelper.StringNode("fe80::/10"))
        };
        AddRule(ruleObj);
    }

    private void TemplateWebPorts_Click(object sender, RoutedEventArgs e)
    {
        var ruleObj = new JsonObject
        {
            ["port"] = new JsonArray(
                JsonFormatHelper.IntNode(80),
                JsonFormatHelper.IntNode(443),
                JsonFormatHelper.IntNode(8080),
                JsonFormatHelper.IntNode(8443))
        };
        AddRule(ruleObj);
    }

    // ============================================================
    //  保存与编译 (Save & Compile)
    // ============================================================
    private string BuildRuleSetJson()
    {
        var rules = new List<JsonObject>();
        for (int i = 0; i < _ruleCards.Count; i++)
        {
            try
            {
                rules.Add(_ruleCards[i].CollectRule());
            }
            catch (FormatException ex)
            {
                throw new FormatException($"规则 {i + 1}: {ex.Message}", ex);
            }
        }
        var root = RuleSetBuilder.BuildRuleSet(rules);
        return root.ToPrettyString();
    }

    private async void BtnSaveAndCompile_Click(object sender, RoutedEventArgs e)
    {
        if (_ruleCards.Count == 0)
        {
            await JsonPreviewHelper.ShowError(this.XamlRoot, "提示", "请至少添加一条规则！");
            return;
        }

        var name = TxtRuleSetName.Text.Trim();
        if (string.IsNullOrEmpty(name)) name = "custom-rules";
        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileNameWithoutExtension(name);

        var jsonPath = Path.Combine(_rulesetDir, $"{name}.json");
        var srsPath = Path.Combine(_rulesetDir, $"{name}.srs");

        try
        {
            var jsonStr = BuildRuleSetJson();
            await File.WriteAllTextAsync(jsonPath, jsonStr);

            // 执行 sing-box rule-set compile
            var (exitCode, output, durationMs) = await CompileRuleSetAsync(jsonPath, srsPath);
            if (exitCode == 0)
            {
                var srsFi = new FileInfo(srsPath);
                var sizeKb = Math.Round((double)srsFi.Length / 1024, 2);
                await JsonPreviewHelper.ShowConfirm(this.XamlRoot, "编译成功",
                    $"规则集已成功保存并编译为 .srs 二进制格式！\n\nJSON 源码: {jsonPath}\nSRS 二进制: {srsPath} ({sizeKb} KB)\n编译耗时: {durationMs} ms");
            }
            else
            {
                await JsonPreviewHelper.ShowError(this.XamlRoot, "SRS 编译失败",
                    $"JSON 文件已保存，但编译 SRS 失败 (Code: {exitCode}):\n\n{output}");
            }
            RefreshRepoList();
        }
        catch (Exception ex)
        {
            await JsonPreviewHelper.ShowError(this.XamlRoot, "保存失败", ex.Message);
        }
    }

    private async void BtnSaveJsonOnly_Click(object sender, RoutedEventArgs e)
    {
        if (_ruleCards.Count == 0)
        {
            await JsonPreviewHelper.ShowError(this.XamlRoot, "提示", "请至少添加一条规则！");
            return;
        }

        var name = TxtRuleSetName.Text.Trim();
        if (string.IsNullOrEmpty(name)) name = "custom-rules";
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            name += ".json";

        var jsonPath = Path.Combine(_rulesetDir, name);
        try
        {
            var jsonStr = BuildRuleSetJson();
            await File.WriteAllTextAsync(jsonPath, jsonStr);
            await JsonPreviewHelper.ShowConfirm(this.XamlRoot, "保存成功", $"规则集 JSON 源码已成功保存至:\n{jsonPath}");
            RefreshRepoList();
        }
        catch (Exception ex)
        {
            await JsonPreviewHelper.ShowError(this.XamlRoot, "保存失败", ex.Message);
        }
    }

    private async void BtnPreviewWorkbenchJson_Click(object sender, RoutedEventArgs e)
    {
        if (_ruleCards.Count == 0)
        {
            await JsonPreviewHelper.ShowError(this.XamlRoot, "提示", "工作台中尚无规则！");
            return;
        }
        try
        {
            var jsonStr = BuildRuleSetJson();
            await JsonPreviewHelper.ShowPreview(this.XamlRoot, "规则集预览 — JSON (version: 5)", jsonStr);
        }
        catch (Exception ex)
        {
            await JsonPreviewHelper.ShowError(this.XamlRoot, "无法预览规则集", ex.Message);
        }
    }

    private async void BtnImportJson_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow.CurrentInstance == null) return;
        var path = await FileHelper.PickOpenFile(MainWindow.CurrentInstance, "JSON 规则集", "*.json");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

        try
        {
            var content = await File.ReadAllTextAsync(path);
            var (err, rules) = RuleSetBuilder.ValidateAndParse(content);
            if (err != null)
            {
                await JsonPreviewHelper.ShowError(this.XamlRoot, "导入校验失败", err);
                return;
            }

            _ruleCards.Clear();
            RulesCardsContainer.Children.Clear();
            foreach (var r in rules)
            {
                AddRule(r);
            }
            TxtRuleSetName.Text = Path.GetFileNameWithoutExtension(path);
            UpdateCount();
        }
        catch (Exception ex)
        {
            await JsonPreviewHelper.ShowError(this.XamlRoot, "导入失败", ex.Message);
        }
    }

    private void BtnOpenRuleSetDir_Click(object sender, RoutedEventArgs e)
    {
        FileHelper.OpenDirectory(_rulesetDir);
    }

    // ============================================================
    //  源码与编译控制台 (Compiler & Source)
    // ============================================================
    private async void CompilerSyncFromWorkbench_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            TxtCompilerJson.Text = BuildRuleSetJson();
            TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 已从可视化工作台成功生成并同步规则集源码 (包含 {_ruleCards.Count} 条规则)。";
        }
        catch (Exception ex)
        {
            TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 同步失败: {ex.Message}";
            await JsonPreviewHelper.ShowError(this.XamlRoot, "无法同步规则集", ex.Message);
        }
    }

    private void CompilerFormatJson_Click(object sender, RoutedEventArgs e)
    {
        var text = TxtCompilerJson.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            using var doc = JsonDocument.Parse(text);
            TxtCompilerJson.Text = doc.ToPrettyString();
            TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] JSON 代码格式化成功。";
        }
        catch (Exception ex)
        {
            TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] JSON 格式化错误: {ex.Message}";
        }
    }

    private async void CompilerCompile_Click(object sender, RoutedEventArgs e)
    {
        var text = TxtCompilerJson.Text.Trim();
        if (string.IsNullOrEmpty(text))
        {
            TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 错误: 源码编辑框内容为空，无法编译。";
            return;
        }

        var name = TxtRuleSetName.Text.Trim();
        if (string.IsNullOrEmpty(name)) name = "custom-rules";
        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileNameWithoutExtension(name);

        var jsonPath = Path.Combine(_rulesetDir, $"{name}.json");
        var srsPath = Path.Combine(_rulesetDir, $"{name}.srs");

        TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 正在将编辑框内容写入临时文件并调用 sing-box.exe rule-set compile ...\n";

        try
        {
            await File.WriteAllTextAsync(jsonPath, text);
            var (exitCode, output, durationMs) = await CompileRuleSetAsync(jsonPath, srsPath);
            if (exitCode == 0)
            {
                var srsFi = new FileInfo(srsPath);
                var sizeKb = Math.Round((double)srsFi.Length / 1024, 2);
                TxtCompilerOutput.Text += $"[✓ 编译成功]\n产物: {srsPath}\n文件大小: {sizeKb} KB\n编译耗时: {durationMs} ms\n命令退出码: 0\n\n{output}";
            }
            else
            {
                TxtCompilerOutput.Text += $"[✗ 编译失败] (退出码: {exitCode}):\n{output}";
            }
            RefreshRepoList();
        }
        catch (Exception ex)
        {
            TxtCompilerOutput.Text += $"[异常] 编译过程出错: {ex.Message}";
        }
    }

    private async void CompilerDecompile_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow.CurrentInstance == null) return;
        var srsPath = await FileHelper.PickOpenFile(MainWindow.CurrentInstance, "SRS 二进制规则集", "*.srs");
        if (string.IsNullOrEmpty(srsPath) || !File.Exists(srsPath)) return;

        var jsonPath = Path.ChangeExtension(srsPath, ".decompiled.json");
        TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 正在反编译 SRS: {srsPath} -> {jsonPath} ...\n";

        var (exitCode, output, durationMs) = await DecompileRuleSetAsync(srsPath, jsonPath);
        if (exitCode == 0 && File.Exists(jsonPath))
        {
            TxtCompilerJson.Text = await File.ReadAllTextAsync(jsonPath);
            TxtCompilerOutput.Text += $"[✓ 反编译成功] 耗时: {durationMs} ms\n已载入反编译后的 JSON 源码到上方编辑器。\n\n{output}";
        }
        else
        {
            TxtCompilerOutput.Text += $"[✗ 反编译失败] (退出码: {exitCode}):\n{output}";
        }
    }

    private void CompilerCopyJson_Click(object sender, RoutedEventArgs e)
    {
        var pkg = new DataPackage();
        pkg.SetText(TxtCompilerJson.Text);
        Clipboard.SetContent(pkg);
        TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 已复制规则集源码到系统剪贴板。";
    }

    private async void CompilerSaveJson_Click(object sender, RoutedEventArgs e)
    {
        var name = TxtRuleSetName.Text.Trim();
        if (string.IsNullOrEmpty(name)) name = "custom-rules";
        if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            name += ".json";

        var jsonPath = Path.Combine(_rulesetDir, name);
        try
        {
            await File.WriteAllTextAsync(jsonPath, TxtCompilerJson.Text);
            TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 规则集 JSON 已成功保存至: {jsonPath}";
            RefreshRepoList();
        }
        catch (Exception ex)
        {
            TxtCompilerOutput.Text = $"[{DateTime.Now:HH:mm:ss}] 保存失败: {ex.Message}";
        }
    }

    // ============================================================
    //  本地规则集仓库 (Rule-Sets Repository)
    // ============================================================
    private void RepoRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshRepoList();
    }

    private async void RepoImportFile_Click(object sender, RoutedEventArgs e)
    {
        if (MainWindow.CurrentInstance == null) return;
        var path = await FileHelper.PickOpenFile(MainWindow.CurrentInstance, "规则集文件 (*.json, *.srs)", "*.json;*.srs");
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            try
            {
                var destName = Path.GetFileName(path);
                var destPath = Path.Combine(_rulesetDir, destName);
                File.Copy(path, destPath, overwrite: true);
                RefreshRepoList();
            }
            catch { }
        }
    }

    private void RefreshRepoList()
    {
        RepoFilesContainer.Children.Clear();
        if (!Directory.Exists(_rulesetDir)) return;

        var files = Directory.GetFiles(_rulesetDir, "*.*")
            .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".srs", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => File.GetLastWriteTime(f))
            .ToList();

        if (files.Count == 0)
        {
            RepoFilesContainer.Children.Add(new TextBlock
            {
                Text = "暂无已保存的规则集文件。在工作台生成或编译后将在此处呈现。",
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                Margin = new Thickness(0, 16, 0, 0)
            });
            return;
        }

        foreach (var file in files)
        {
            var card = CreateRepoFileCard(file);
            RepoFilesContainer.Children.Add(card);
        }
    }

    private FrameworkElement CreateRepoFileCard(string filePath)
    {
        var fi = new FileInfo(filePath);
        var isSrs = filePath.EndsWith(".srs", StringComparison.OrdinalIgnoreCase);

        var border = new Border
        {
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 12, 16, 12)
        };

        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var infoStack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        nameRow.Children.Add(new FontIcon
        {
            Glyph = isSrs ? "\uEC7A" : "\uE8A5",
            FontSize = 16,
            Foreground = isSrs ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 230, 126, 34)) : (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]
        });

        var badge = new Border
        {
            Background = isSrs ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 230, 126, 34)) : (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2)
        };
        badge.Child = new TextBlock
        {
            Text = isSrs ? "SRS 二进制" : "JSON 源码",
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White)
        };
        nameRow.Children.Add(badge);

        nameRow.Children.Add(new TextBlock
        {
            Text = fi.Name,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        infoStack.Children.Add(nameRow);

        var sizeKb = Math.Round((double)fi.Length / 1024, 2);
        var timeStr = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
        infoStack.Children.Add(new TextBlock
        {
            Text = $"文件大小: {sizeKb} KB  |  修改时间: {timeStr}  |  路径: {fi.FullName}",
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        });

        grid.Children.Add(infoStack);
        Grid.SetColumn(infoStack, 0);

        // 操作按钮
        var actionStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };

        if (!isSrs)
        {
            // JSON 操作: 载入工作台, 一键编译为 SRS, 系统记事本打开
            var btnLoad = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { new FontIcon { Glyph = "\uE82D", FontSize = 12 }, new TextBlock { Text = "载入工作台" } }
                }
            };
            ToolTipService.SetToolTip(btnLoad, "将此 JSON 规则解析并导入到可视化工作台");
            btnLoad.Click += async (s, e) =>
            {
                try
                {
                    var content = await File.ReadAllTextAsync(filePath);
                    var (err, rules) = RuleSetBuilder.ValidateAndParse(content);
                    if (err == null)
                    {
                        _ruleCards.Clear();
                        RulesCardsContainer.Children.Clear();
                        foreach (var r in rules) AddRule(r);
                        TxtRuleSetName.Text = Path.GetFileNameWithoutExtension(filePath);
                        UpdateCount();
                        BtnTabWorkbench.IsChecked = true;
                        TabButton_Click(BtnTabWorkbench, new RoutedEventArgs());
                    }
                }
                catch { }
            };
            actionStack.Children.Add(btnLoad);

            var btnCompile = new Button
            {
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { new FontIcon { Glyph = "\uEC7A", FontSize = 12 }, new TextBlock { Text = "编译为 .srs" } }
                }
            };
            ToolTipService.SetToolTip(btnCompile, "直接调用 sing-box.exe 编译为二进制 .srs 文件");
            btnCompile.Click += async (s, e) =>
            {
                var targetSrs = Path.ChangeExtension(filePath, ".srs");
                var (code, outLog, ms) = await CompileRuleSetAsync(filePath, targetSrs);
                if (code == 0)
                {
                    await JsonPreviewHelper.ShowConfirm(this.XamlRoot, "编译完成", $"成功编译产出:\n{targetSrs}\n耗时: {ms} ms");
                    RefreshRepoList();
                }
                else
                {
                    await JsonPreviewHelper.ShowError(this.XamlRoot, "编译失败", outLog);
                }
            };
            actionStack.Children.Add(btnCompile);

            var btnOpenEdit = new Button
            {
                Content = new FontIcon { Glyph = "\uE70F", FontSize = 12 }
            };
            ToolTipService.SetToolTip(btnOpenEdit, "在系统文本编辑器中打开");
            btnOpenEdit.Click += (s, e) => FileHelper.OpenInTextEditor(filePath);
            actionStack.Children.Add(btnOpenEdit);
        }
        else
        {
            // SRS 操作: 反编译为 JSON
            var btnDecompile = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { new FontIcon { Glyph = "\uE8A5", FontSize = 12 }, new TextBlock { Text = "反编译为 JSON" } }
                }
            };
            ToolTipService.SetToolTip(btnDecompile, "反编译此 SRS 为 JSON 规则集源码");
            btnDecompile.Click += async (s, e) =>
            {
                var targetJson = Path.ChangeExtension(filePath, ".decompiled.json");
                var (code, outLog, ms) = await DecompileRuleSetAsync(filePath, targetJson);
                if (code == 0)
                {
                    await JsonPreviewHelper.ShowConfirm(this.XamlRoot, "反编译完成", $"成功反编译产出:\n{targetJson}\n耗时: {ms} ms");
                    RefreshRepoList();
                }
                else
                {
                    await JsonPreviewHelper.ShowError(this.XamlRoot, "反编译失败", outLog);
                }
            };
            actionStack.Children.Add(btnDecompile);
        }

        var btnOpenDir = new Button
        {
            Content = new FontIcon { Glyph = "\uE838", FontSize = 12 }
        };
        ToolTipService.SetToolTip(btnOpenDir, "在资源管理器中定位");
        btnOpenDir.Click += (s, e) => FileHelper.OpenDirectory(filePath);
        actionStack.Children.Add(btnOpenDir);

        var btnDelete = new Button
        {
            Content = new FontIcon { Glyph = "\uE74D", FontSize = 12 }
        };
        ToolTipService.SetToolTip(btnDelete, "删除此规则集文件");
        btnDelete.Click += async (s, e) =>
        {
            if (await JsonPreviewHelper.ShowConfirm(this.XamlRoot, "确认删除", $"确定永久删除规则集文件「{fi.Name}」？"))
            {
                try
                {
                    File.Delete(filePath);
                    RefreshRepoList();
                }
                catch { }
            }
        };
        actionStack.Children.Add(btnDelete);

        grid.Children.Add(actionStack);
        Grid.SetColumn(actionStack, 1);

        border.Child = grid;
        return border;
    }

    // ============================================================
    //  内核进程调用辅助 (sing-box rule-set compile / decompile)
    // ============================================================
    private static async Task<(int ExitCode, string Output, long DurationMs)> CompileRuleSetAsync(string jsonPath, string srsPath)
    {
        var sw = Stopwatch.StartNew();
        var (code, output) = await ProcessHelper.CompileRuleSet(jsonPath, srsPath);
        sw.Stop();
        return (code, output, sw.ElapsedMilliseconds);
    }

    private static async Task<(int ExitCode, string Output, long DurationMs)> DecompileRuleSetAsync(string srsPath, string jsonPath)
    {
        var sw = Stopwatch.StartNew();
        var (code, output) = await ProcessHelper.DecompileRuleSet(srsPath, jsonPath);
        sw.Stop();
        return (code, output, sw.ElapsedMilliseconds);
    }
}
