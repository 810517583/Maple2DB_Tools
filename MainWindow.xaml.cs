using System.Collections.ObjectModel;
using System.Data;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MySql.Data.MySqlClient;

namespace MeretMarketManager;

public partial class MainWindow : Window
{
    // ── Db state ─────────────────────────────────
    MySqlConnection? _conn;
    string _tableName = "shop_merat_custom.xml";
    bool _connected => _conn?.State == ConnectionState.Open;

    // ── Data ─────────────────────────────────────
    readonly ObservableCollection<MeretItem> _allItems = new();
    MeretItem? _selectedItem;
    MeretItem? _editItem;

    // ── Item Names ──────────────────────────────
    Dictionary<int, string> _itemNames = new();  // id -> name
    Dictionary<string, List<int>> _nameToIds = new(StringComparer.OrdinalIgnoreCase);  // name -> ids

    // ── Language ────────────────────────────────
    bool _isEnglish = false;
    public static bool IsEnglish { get; private set; }

    // ────────────────────────────────────────────
    public MainWindow()
    {
        InitializeComponent();
        DgItems.ItemsSource = _allItems;
        LoadEnvConfig();
        LoadItemNames();
    }

    // ── Load item names from shopitemname.xml ───
    void LoadItemNames()
    {
        var xmlFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shopitemname.xml");
        if (!File.Exists(xmlFile))
            xmlFile = Path.Combine(Environment.CurrentDirectory, "shopitemname.xml");
        if (!File.Exists(xmlFile)) return;

        try
        {
            var lines = File.ReadAllLines(xmlFile);
            foreach (var line in lines)
            {
                // Parse: <key id="11220051" class="" name="甜米樱桃冰淇淋耳环（男）" />
                var idMatch = System.Text.RegularExpressions.Regex.Match(line, @"id=""(\d+)""");
                var nameMatch = System.Text.RegularExpressions.Regex.Match(line, @"name=""([^""]+)""");
                if (idMatch.Success && nameMatch.Success)
                {
                    var id = int.Parse(idMatch.Groups[1].Value);
                    var name = nameMatch.Groups[1].Value;
                    _itemNames[id] = name;

                    // Build reverse index (name -> ids)
                    if (!_nameToIds.ContainsKey(name))
                        _nameToIds[name] = new List<int>();
                    _nameToIds[name].Add(id);
                }
            }
            SetStatus($"已加载 {_itemNames.Count} 个物品名称");
        }
        catch (Exception ex)
        {
            SetStatus($"加载物品名称失败: {ex.Message}");
        }
    }

    // ── Load .env config ─────────────────────────
    void LoadEnvConfig()
    {
        var envFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".env");
        if (!File.Exists(envFile))
            envFile = Path.Combine(Environment.CurrentDirectory, ".env");

        if (File.Exists(envFile))
        {
            foreach (var line in File.ReadAllLines(envFile))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
                var idx = trimmed.IndexOf('=');
                if (idx <= 0) continue;
                var k = trimmed[..idx].Trim();
                var v = trimmed[(idx + 1)..].Trim();
                switch (k)
                {
                    case "DB_IP":         TxbDbHost.Text = v;  break;
                    case "DB_PORT":       TxbDbPort.Text = v;  break;
                    case "DB_USER":        TxbDbUser.Text = v;  break;
                    case "DATA_DB_NAME":  TxbDbName.Text = v;  break;
                    case "MERET_TABLE":    _tableName = v;       break;
                }
            }
        }
    }

    // ── Connection ───────────────────────────────
    void SetStatus(string msg, bool ok = false)
    {
        TxtStatus.Text = msg;
        DotStatus.Fill = new SolidColorBrush(ok ? Color.FromRgb(72, 187, 120) : Color.FromRgb(252, 129, 129));
    }

    void BtnConnect_Click(object sender, RoutedEventArgs e)
    {
        if (_connected) { Disconnect(); return; }

        try
        {
            var cs = $"Server={TxbDbHost.Text};Port={TxbDbPort.Text};Database={TxbDbName.Text};" +
                     $"User={TxbDbUser.Text};Password={TxbDbPass.Password};OldGuids=true;AllowUserVariables=true;";
            _conn = new MySqlConnection(cs);
            _conn.Open();
            TxbDbHost.IsEnabled = TxbDbPort.IsEnabled = TxbDbUser.IsEnabled =
                TxbDbPass.IsEnabled = TxbDbName.IsEnabled = false;
            BtnConnect.Content = "断开";
            SetStatus($"已连接 {TxbDbHost.Text}:{TxbDbPort.Text}/{TxbDbName.Text}", true);
            RefreshData();
        }
        catch (Exception ex)
        {
            SetStatus("连接失败: " + ex.Message);
            _conn?.Dispose();
            _conn = null;
        }
    }

    void Disconnect()
    {
        _conn?.Dispose();
        _conn = null;
        _allItems.Clear();
        TxbDbHost.IsEnabled = TxbDbPort.IsEnabled = TxbDbUser.IsEnabled =
            TxbDbPass.IsEnabled = TxbDbName.IsEnabled = true;
        BtnConnect.Content = _isEnglish ? "Connect" : "连接";
        SetStatus(_isEnglish ? "Disconnected" : "未连接");
        TxtItemCount.Text = "0 items";
    }

    // ── Language Switch ──────────────────────────
    void BtnLang_Click(object sender, RoutedEventArgs e)
    {
        _isEnglish = !_isEnglish;
        ApplyLanguage();
    }

    void ApplyLanguage()
    {
        IsEnglish = _isEnglish;

        // ── 动态/需要特殊处理的元素 ──
        BtnLang.Content = _isEnglish ? "中" : "EN";
        BtnConnect.Content = _connected
            ? (_isEnglish ? "Disconnect" : "断开")
            : (_isEnglish ? "Connect" : "连接");
        TxbSearchLabel.Text = _isEnglish ? "Search:" : "搜索:";

        // TabItem.Header 不在逻辑树遍历范围内，单独处理
        TabList.Header  = _isEnglish ? "Item List"     : "商品列表";
        TabAdd.Header   = _isEnglish ? "Add Item"      : "添加商品";
        TabEdit.Header  = _isEnglish ? "Edit Item"     : "编辑商品";
        TabImport.Header = _isEnglish ? "Import/Export" : "导入导出";

        // 状态栏
        if (!_connected) SetStatus(_isEnglish ? "Disconnected" : "未连接");

        // 刷新 DataGrid 以更新计算属性（CurrencyTypeStr 等）
        DgItems.Items.Refresh();

        // 窗口标题
        Title = _isEnglish ? "Maple2DB — Server Manager" : "Maple2DB — 服务器管理";

        // TabId 下拉（Tag 匹配，不走树遍历）
        UpdateTabIdComboBoxes();

        // ── 逻辑树遍历，批量翻译所有静态文本 ──
        var pairs = new (string Zh, string En)[]
        {
            // 一级菜单
            ("市场", "Market"),
            ("用户管理", "Users"),
            ("更多", "More"),
            // 二级菜单（用户）
            ("用户列表", "User List"),
            ("添加用户", "Add User"),
            // 区块标题
            ("基本信息", "Basic Info"),
            ("价格与促销", "Price & Promo"),
            ("购买限制", "Purchase Limits"),
            // 按钮
            ("刷新", "Refresh"),
            ("删除选中", "Delete"),
            ("编辑选中", "Edit"),
            ("保存修改", "Save"),
            ("浏览...", "Browse..."),
            ("导入", "Import"),
            ("导出", "Export"),
            // 导入导出标签
            ("导入 CSV:", "Import CSV:"),
            ("导出 CSV:", "Export CSV:"),
            // Label（带中文备注的）
            ("Name (搜索自动填充)", "Name (auto-fill)"),
            ("Price (蓝钻) *", "Price (Meret) *"),
            ("Duration (天，0=永久)", "Duration (days, 0=perm)"),
            ("ParentId (用于礼包组合)", "ParentId (bundles)"),
            ("SalePrice (促销价，为0则不促销)", "SalePrice (0=no promo)"),
            ("SaleStart (YYYYMMDD，如20260101，留空=现在开始)", "SaleStart (YYYYMMDD, blank=now)"),
            ("SaleEnd (YYYYMMDD，如20261231，留空=永久)", "SaleEnd (YYYYMMDD, blank=forever)"),
            ("Banner 标签", "Banner Label"),
            ("PromoName (促销名称)", "PromoName"),
            ("PromoStart / PromoEnd (YYYYMMDD)", "PromoStart / PromoEnd (YYYYMMDD)"),
            ("JobRequirement (十六进制，如FFF=全职业)", "JobReq (hex, FFF=all)"),
            ("Duration (天)", "Duration (days)"),
            ("JobReq (十六进制)", "JobReq (hex)"),
            // ComboBox — 品质
            ("普通 (1)", "Common (1)"),
            ("稀有 (2)", "Rare (2)"),
            ("史诗 (3)", "Epic (3)"),
            ("传说 (4)", "Legendary (4)"),
            ("神话 (5)", "Mythic (5)"),
            // ComboBox — 货币
            ("蓝钻 (1)", "Meret (1)"),
            ("红钻 (2)", "Red Meret (2)"),
            // CheckBox
            ("RestockUnavailable (不复刻)", "RestockUnavailable"),
            ("PcCafe (网吧专属)", "PcCafe"),
            ("Giftable (可赠送)", "Giftable"),
            ("ShowSaleTime (显示促销时间)", "ShowSaleTime"),
        };

        var map = _isEnglish
            ? pairs.ToDictionary(p => p.Zh, p => p.En, StringComparer.Ordinal)
            : pairs.ToDictionary(p => p.En, p => p.Zh, StringComparer.Ordinal);

        WalkLogicalTree(this, map);
    }

    /// <summary>
    /// 递归遍历逻辑树，按翻译字典替换 TextBlock / Label / Button / ComboBoxItem / CheckBox 的文本。
    /// </summary>
    static void WalkLogicalTree(DependencyObject parent, Dictionary<string, string> map)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is not DependencyObject dep) continue;
            switch (dep)
            {
                case TextBlock tb when !string.IsNullOrEmpty(tb.Text) && map.TryGetValue(tb.Text, out var tv):
                    tb.Text = tv; break;
                case Label lbl when lbl.Content is string ls && map.TryGetValue(ls, out var lv):
                    lbl.Content = lv; break;
                case Button btn when btn.Content is string bs && map.TryGetValue(bs, out var bv):
                    btn.Content = bv; break;
                case ComboBoxItem cbi when cbi.Content is string cs && map.TryGetValue(cs, out var cv):
                    cbi.Content = cv; break;
                case CheckBox chk when chk.Content is string cks && map.TryGetValue(cks, out var ckv):
                    chk.Content = ckv; break;
            }
            WalkLogicalTree(dep, map);
        }
    }

    void UpdateTabIdComboBoxes()
    {
        // Update filter combobox
        var filterItems = new (string Zh, string En)[]
        {
            ("全部", "All"),
            ("10 — 推荐", "10 — Featured"),
            ("11 — 新品", "11 — New"),
            ("40000 — 礼包", "40000 — Package"),
            ("40100 — 时装", "40100 — Fashion"),
            ("40200 — 召唤", "40200 — Summon"),
            ("40300 — 功能/消耗", "40300 — Function"),
            ("40400 — 表情动作", "40400 — Emote"),
            ("40500 — 徽章", "40500 — Badge"),
            ("40600 — 乐器", "40600 — Instrument")
        };

        for (int i = 0; i < CmbTabFilter.Items.Count && i < filterItems.Length; i++)
        {
            if (CmbTabFilter.Items[i] is ComboBoxItem ci)
                ci.Content = _isEnglish ? filterItems[i].En : filterItems[i].Zh;
        }

        // Update add/edit comboboxes
        var tabItems = new (string Zh, string En)[]
        {
            ("10 — 推荐", "10 — Featured"),
            ("11 — 新品", "11 — New"),
            ("40000 — 礼包", "40000 — Package"),
            ("40100 — 时装", "40100 — Fashion"),
            ("40101 — 武器", "40101 — Weapon"),
            ("40102 — 帽子", "40102 — Hat"),
            ("40103 — 连身衣", "40103 — Outfit"),
            ("40104 — 上装", "40104 — Top"),
            ("40105 — 下装", "40105 — Bottom"),
            ("40106 — 手套", "40106 — Gloves"),
            ("40107 — 鞋子", "40107 — Shoes"),
            ("40108 — 披风", "40108 — Cape"),
            ("40109 — 饰品", "40109 — Accessory"),
            ("40110 — 皮肤", "40110 — Skin"),
            ("40200 — 召唤", "40200 — Summon"),
            ("40201 — 陆地坐骑", "40201 — Ground Mount"),
            ("40202 — 飞行坐骑", "40202 — Flying Mount"),
            ("40203 — 宠物", "40203 — Pet"),
            ("40300 — 功能/消耗", "40300 — Function"),
            ("40400 — 表情动作", "40400 — Emote"),
            ("40500 — 徽章", "40500 — Badge"),
            ("40600 — 乐器", "40600 — Instrument")
        };

        for (int i = 0; i < CmbAddTabId.Items.Count && i < tabItems.Length; i++)
        {
            if (CmbAddTabId.Items[i] is ComboBoxItem ci)
                ci.Content = _isEnglish ? tabItems[i].En : tabItems[i].Zh;
        }

        for (int i = 0; i < CmbEditTabId.Items.Count && i < tabItems.Length; i++)
        {
            if (CmbEditTabId.Items[i] is ComboBoxItem ci)
                ci.Content = _isEnglish ? tabItems[i].En : tabItems[i].Zh;
        }
    }

    // ── Load from DB ─────────────────────────────
    void RefreshData()
    {
        if (!_connected) return;
        try
        {
            var cmd = _conn!.CreateCommand();
            cmd.CommandText = "SELECT `Table` FROM `server-table` WHERE `Name` = @name";
            cmd.Parameters.AddWithValue("@name", _tableName);
            var raw = cmd.ExecuteScalar()?.ToString();
            if (string.IsNullOrEmpty(raw)) { SetStatus("表不存在: " + _tableName); return; }

            var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            // detect structure: either { "!": "meretMarket", "Entries": {...} } or { "Entries": {...} }
            JsonElement entries;
            if (root.TryGetProperty("Entries", out entries) ||
                root.EnumerateObject().Any(p => p.Name != "!"))
            {
                // find the Entries property
                entries = root.GetProperty("Entries");
            }
            else
            {
                SetStatus("无法解析 Entries 结构"); return;
            }

            _allItems.Clear();
            foreach (var prop in entries.EnumerateObject())
            {
                var item = ParseEntry(prop.Name, prop.Value);
                if (item != null) _allItems.Add(item);
            }

            ApplyFilter();
            TxtItemCount.Text = $"{_allItems.Count} items";
            SetStatus($"已加载 {_allItems.Count} 条商品", true);
        }
        catch (Exception ex)
        {
            SetStatus("加载失败: " + ex.Message);
        }
    }

    MeretItem? ParseEntry(string key, JsonElement el)
    {
        try
        {
            var item = new MeretItem { Id = int.TryParse(key, out var k) ? k : 0 };
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "Id":              item.Id              = prop.Value.GetInt32(); break;
                    case "ParentId":         item.ParentId        = prop.Value.GetInt32(); break;
                    case "TabId":            item.TabId           = prop.Value.GetInt32(); break;
                    case "Banner":           item.Banner          = prop.Value.GetString() ?? ""; break;
                    case "BannerTag":        item.BannerTag       = prop.Value.GetInt32(); break;
                    case "ItemId":           item.ItemId          = prop.Value.GetInt32(); break;
                    case "Rarity":           item.Rarity          = prop.Value.GetInt32(); break;
                    case "Quantity":         item.Quantity        = prop.Value.GetInt32(); break;
                    case "BonusQuantity":    item.BonusQuantity   = prop.Value.GetInt32(); break;
                    case "DurationInDays":   item.DurationInDays  = prop.Value.GetInt32(); break;
                    case "SaleTag":          item.SaleTag         = prop.Value.GetInt32(); break;
                    case "CurrencyType":     item.CurrencyType    = prop.Value.GetInt32(); break;
                    case "Price":            item.Price            = prop.Value.GetInt64(); break;
                    case "SalePrice":        item.SalePrice       = prop.Value.GetInt64(); break;
                    case "SaleStartTime":    item.SaleStartTime   = prop.Value.GetInt64(); break;
                    case "SaleEndTime":      item.SaleEndTime     = prop.Value.GetInt64(); break;
                    case "JobRequirement":   item.JobRequirement  = prop.Value.GetInt32(); break;
                    case "RestockUnavailable": item.RestockUnavailable = prop.Value.GetBoolean(); break;
                    case "RequireMinLevel":  item.RequireMinLevel = prop.Value.GetInt32(); break;
                    case "RequireMaxLevel":  item.RequireMaxLevel = prop.Value.GetInt32(); break;
                    case "RequireAchievementId":   item.RequireAchievementId   = prop.Value.GetInt32(); break;
                    case "RequireAchievementRank": item.RequireAchievementRank = prop.Value.GetInt32(); break;
                    case "PcCafe":           item.PcCafe          = prop.Value.GetBoolean(); break;
                    case "Giftable":         item.Giftable        = prop.Value.GetBoolean(); break;
                    case "ShowSaleTime":     item.ShowSaleTime    = prop.Value.GetBoolean(); break;
                    case "PromoName":        item.PromoName       = prop.Value.GetString() ?? ""; break;
                    case "PromoStartTime":   item.PromoStartTime  = prop.Value.GetInt64(); break;
                    case "PromoEndTime":     item.PromoEndTime    = prop.Value.GetInt64(); break;
                }
            }
            return item;
        }
        catch { return null; }
    }

    // ── Save to DB ───────────────────────────────
    bool SaveToDb()
    {
        if (!_connected)
        {
            MessageBox.Show("数据库未连接，无法保存！", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        try
        {
            // Build the JSON object - entries use consecutive index keys (0, 1, 2...)
            var dict = new Dictionary<string, object?> { { "!", "meretMarket" } };
            var entries = new Dictionary<string, object?>();
            int index = 0;
            foreach (var item in _allItems.OrderBy(x => x.Id))
            {
                entries[$"{index++}"] = item.ToDict();
            }
            dict["Entries"] = entries;

            var json = JsonSerializer.Serialize(dict, new JsonSerializerOptions
            {
                WriteIndented = false,
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });

            var cmd = _conn!.CreateCommand();
            cmd.CommandText = "UPDATE `server-table` SET `Table` = @t WHERE `Name` = @name";
            cmd.Parameters.AddWithValue("@t", json);
            cmd.Parameters.AddWithValue("@name", _tableName);
            var affected = cmd.ExecuteNonQuery();
            if (affected == 0)
            {
                SetStatus("UPDATE 0 rows — 表可能不存在");
                MessageBox.Show($"保存失败：表 {_tableName} 不存在或未更新", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            else
            {
                SetStatus($"已保存 {json.Length} bytes", true);
                return true;
            }
        }
        catch (Exception ex)
        {
            SetStatus("保存失败: " + ex.Message);
            MessageBox.Show("保存失败: " + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    void ApplyFilter()
    {
        if (_allItems == null || TxbSearch == null || DgItems == null) return; // Not initialized yet
        
        // Parse TabId filter from XAML ComboBox Tag (string to int)
        int tabFilter = -1;
        if (CmbTabFilter.SelectedItem is ComboBoxItem ci && ci.Tag != null)
        {
            int.TryParse(ci.Tag.ToString(), out tabFilter);
            if (tabFilter == 0) tabFilter = -1; // "全部" has Tag="0", treat as no filter
        }
        var search = TxbSearch.Text.Trim();

        IEnumerable<MeretItem> filtered = _allItems;
        if (tabFilter > 0) filtered = filtered.Where(i => i.TabId == tabFilter);
        if (!string.IsNullOrEmpty(search))
        {
            if (int.TryParse(search, out var nid))
                filtered = filtered.Where(i => i.ItemId == nid || i.Id == nid || i.ParentId == nid);
            else
                filtered = filtered.Where(i =>
                    (i.Banner?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (i.PromoName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        DgItems.ItemsSource = filtered.ToList();
    }

    // ── Filter events ────────────────────────────
    void TxbSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    void CmbTabFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshData();
        ApplyFilter();
    }

    // ── DataGrid selection ────────────────────────
    void DgItems_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedItem = DgItems.SelectedItem as MeretItem;
    }

    void DgItems_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_selectedItem != null)
        {
            MainTab.SelectedIndex = 2; // switch to Edit tab
            LoadEditItem(_selectedItem);
        }
    }

    // ── Checkbox selection ───────────────────────
    void ChkSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox chk)
        {
            bool isChecked = chk.IsChecked ?? false;
            foreach (var item in _allItems)
            {
                item.IsSelected = isChecked;
            }
            DgItems.Items.Refresh();
        }
    }

    void ChkItem_Click(object sender, RoutedEventArgs e)
    {
        // Update delete button text to show count
        int selectedCount = _allItems.Count(i => i.IsSelected);
        if (selectedCount > 0)
        {
            // Could update button content here if desired
        }
    }

    // ── Delete ──────────────────────────────────
    void BtnDeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        // Check for multi-select first
        var selectedItems = _allItems.Where(i => i.IsSelected).ToList();
        
        if (selectedItems.Count == 0 && _selectedItem == null) 
        { 
            MessageBox.Show("请先选中一行（或勾选多行的复选框）"); 
            return; 
        }

        // If no checkbox selection, use single selection
        if (selectedItems.Count == 0 && _selectedItem != null)
        {
            selectedItems.Add(_selectedItem);
        }

        var itemIds = string.Join(", ", selectedItems.Select(i => i.Id));
        var result = MessageBox.Show(
            $"确定删除选中的 {selectedItems.Count} 个商品？\n商品 Id: {itemIds}",
            "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;

        // Remove all selected items and their children
        foreach (var item in selectedItems)
        {
            var parentId = item.Id;
            _allItems.Remove(item);
            // cascade delete children
            var toRemove = _allItems.Where(i => i.ParentId == parentId).ToList();
            foreach (var child in toRemove) _allItems.Remove(child);
        }

        if (!SaveToDb())
        {
            MessageBox.Show("删除失败：无法保存到数据库", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        RefreshData();
        ApplyFilter();
        MessageBox.Show($"已删除 {selectedItems.Count} 个商品", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ── Edit ────────────────────────────────────
    void BtnEditSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem == null) { MessageBox.Show("请先选中一行"); return; }
        MainTab.SelectedIndex = 2;
        LoadEditItem(_selectedItem);
    }

    void LoadEditItem(MeretItem item)
    {
        _editItem = item;
        TxbEditItemId.Text = item.ItemId.ToString();
        TxbEditItemName.Text = _itemNames.TryGetValue(item.ItemId, out var name) ? name : "";
        CmbEditRarity.SelectedIndex = Math.Clamp(item.Rarity - 1, 0, 4);
        TxbEditQty.Text = item.Quantity.ToString();
        TxbEditBonusQty.Text = item.BonusQuantity.ToString();
        TxbEditDuration.Text = item.DurationInDays.ToString();
        TxbEditParentId.Text = item.ParentId.ToString();
        TxbEditTabId.Text = item.TabId.ToString();
        SelectTabCombo(CmbEditTabId, item.TabId);

        TxbEditPrice.Text = item.Price.ToString();
        CmbEditCurrency.SelectedIndex = item.CurrencyType == 1 ? 0 : 1;
        TxbEditSalePrice.Text = item.SalePrice.ToString();
        TxbEditSaleTag.Text = item.SaleTag.ToString();
        TxbEditSaleStart.Text = item.SaleStartTime > 0 ? item.SaleStartTime.ToString() : "";
        TxbEditSaleEnd.Text = item.SaleEndTime > 0 ? item.SaleEndTime.ToString() : "";
        TxbEditBanner.Text = item.Banner;
        TxbEditBannerTag.Text = item.BannerTag.ToString();
        TxbEditPromoName.Text = item.PromoName;
        TxbEditPromoStart.Text = item.PromoStartTime > 0 ? item.PromoStartTime.ToString() : "";
        TxbEditPromoEnd.Text = item.PromoEndTime > 0 ? item.PromoEndTime.ToString() : "";

        TxbEditJobReq.Text = item.JobRequirement.ToString("X");
        TxbEditMinLevel.Text = item.RequireMinLevel.ToString();
        TxbEditMaxLevel.Text = item.RequireMaxLevel.ToString();

        ChkEditNoRestock.IsChecked = item.RestockUnavailable;
        ChkEditPcCafe.IsChecked = item.PcCafe;
        ChkEditGiftable.IsChecked = item.Giftable;
        ChkEditShowSale.IsChecked = item.ShowSaleTime;
    }

    void SelectTabCombo(ComboBox cmb, int value)
    {
        for (int i = 0; i < cmb.Items.Count; i++)
        {
            if (cmb.Items[i] is ComboBoxItem ci && int.TryParse(ci.Tag?.ToString(), out int t) && t == value)
            { cmb.SelectedIndex = i; return; }
        }
        cmb.SelectedIndex = 0;
    }

    void BtnSaveEdit_Click(object sender, RoutedEventArgs e)
    {
        if (_editItem == null) { MessageBox.Show("请先选择要编辑的商品"); return; }
        try
        {
            _editItem.Rarity = CmbEditRarity.SelectedIndex + 1;
            _editItem.Quantity = int.Parse(TxbEditQty.Text);
            _editItem.BonusQuantity = int.Parse(TxbEditBonusQty.Text);
            _editItem.DurationInDays = int.Parse(TxbEditDuration.Text);
            _editItem.ParentId = int.Parse(TxbEditParentId.Text);
            _editItem.TabId = int.TryParse(TxbEditTabId.Text, out var tid) ? tid : 0;
            _editItem.Price = long.Parse(TxbEditPrice.Text);
            _editItem.CurrencyType = CmbEditCurrency.SelectedIndex == 0 ? 1 : 2;
            _editItem.SalePrice = long.Parse(TxbEditSalePrice.Text);
            _editItem.SaleTag = int.Parse(TxbEditSaleTag.Text);
            _editItem.SaleStartTime = ParseTimestamp(TxbEditSaleStart.Text);
            _editItem.SaleEndTime = ParseTimestamp(TxbEditSaleEnd.Text);
            _editItem.Banner = TxbEditBanner.Text;
            _editItem.BannerTag = int.Parse(TxbEditBannerTag.Text);
            _editItem.PromoName = TxbEditPromoName.Text;
            _editItem.PromoStartTime = ParseTimestamp(TxbEditPromoStart.Text);
            _editItem.PromoEndTime = ParseTimestamp(TxbEditPromoEnd.Text);
            _editItem.JobRequirement = int.Parse(TxbEditJobReq.Text, System.Globalization.NumberStyles.HexNumber);
            _editItem.RequireMinLevel = int.Parse(TxbEditMinLevel.Text);
            _editItem.RequireMaxLevel = int.Parse(TxbEditMaxLevel.Text);
            _editItem.RestockUnavailable = ChkEditNoRestock.IsChecked ?? false;
            _editItem.PcCafe = ChkEditPcCafe.IsChecked ?? false;
            _editItem.Giftable = ChkEditGiftable.IsChecked ?? false;
            _editItem.ShowSaleTime = ChkEditShowSale.IsChecked ?? false;

            if (!SaveToDb()) return;
            RefreshData();
            ApplyFilter();
            MessageBox.Show("保存成功！", "成功", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("保存失败: " + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ── Add ─────────────────────────────────────
    void CmbAddTabId_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbAddTabId.SelectedItem is ComboBoxItem ci && ci.Tag != null)
        {
            TxbAddTabId.Text = ci.Tag.ToString();
        }
    }

    void CmbEditTabId_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbEditTabId.SelectedItem is ComboBoxItem ci && ci.Tag != null)
        {
            TxbEditTabId.Text = ci.Tag.ToString();
        }
    }

    // ── Item Name AutoComplete ──────────────────
    bool _isUpdatingName = false;  // 防止循环更新

    void TxbAddItemId_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingName) return;
        var text = TxbAddItemId.Text.Trim();
        
        // 输入完整的 ItemId 时，自动填充 Name
        if (int.TryParse(text, out int itemId))
        {
            TxbAddItemName.Text = _itemNames.TryGetValue(itemId, out var name) ? name : "";
        }

        // 输入至少 5 位数字时，显示匹配项下拉
        if (text.Length >= 5 && int.TryParse(text, out _))
        {
            var matches = _itemNames
                .Where(kvp => kvp.Key.ToString().StartsWith(text))
                .Take(15)
                .ToList();

            if (matches.Count > 0)
            {
                LstAddIdSuggestions.ItemsSource = matches.Select(m => $"{m.Key} - {m.Value}").ToList();
                PopAddIdSuggestions.IsOpen = true;
            }
            else
            {
                PopAddIdSuggestions.IsOpen = false;
            }
        }
        else
        {
            PopAddIdSuggestions.IsOpen = false;
        }
    }

    void TxbAddItemId_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && LstAddIdSuggestions.Items.Count > 0)
        {
            LstAddIdSuggestions.Focus();
            LstAddIdSuggestions.SelectedIndex = 0;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            PopAddIdSuggestions.IsOpen = false;
            e.Handled = true;
        }
    }

    void LstAddIdSuggestions_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LstAddIdSuggestions.SelectedItem is string selected)
        {
            var parts = selected.Split(new[] { " - " }, 2, StringSplitOptions.None);
            if (parts.Length == 2 && int.TryParse(parts[0], out int id))
            {
                _isUpdatingName = true;
                TxbAddItemId.Text = id.ToString();
                TxbAddItemName.Text = parts[1];
                _isUpdatingName = false;
            }
            PopAddIdSuggestions.IsOpen = false;
        }
    }

    void TxbAddItemName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingName) return;
        var text = TxbAddItemName.Text.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < 2)
        {
            PopAddItemSuggestions.IsOpen = false;
            return;
        }

        // 搜索匹配项
        var matches = _nameToIds
            .Where(kvp => kvp.Key.Contains(text, StringComparison.OrdinalIgnoreCase))
            .SelectMany(kvp => kvp.Value.Select(itemId => new { Id = itemId, Name = kvp.Key }))
            .Take(15)
            .ToList();

        if (matches.Count == 0)
        {
            PopAddItemSuggestions.IsOpen = false;
            return;
        }

        LstAddItemSuggestions.ItemsSource = matches.Select(m => $"{m.Id} - {m.Name}").ToList();
        PopAddItemSuggestions.IsOpen = true;
    }

    void TxbAddItemName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && LstAddItemSuggestions.Items.Count > 0)
        {
            LstAddItemSuggestions.Focus();
            LstAddItemSuggestions.SelectedIndex = 0;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            PopAddItemSuggestions.IsOpen = false;
            e.Handled = true;
        }
    }

    void LstAddItemSuggestions_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LstAddItemSuggestions.SelectedItem is string selected)
        {
            var parts = selected.Split(new[] { " - " }, 2, StringSplitOptions.None);
            if (parts.Length == 2 && int.TryParse(parts[0], out int id))
            {
                _isUpdatingName = true;
                TxbAddItemId.Text = id.ToString();
                TxbAddItemName.Text = parts[1];
                _isUpdatingName = false;
            }
            PopAddItemSuggestions.IsOpen = false;
        }
    }

    void TxbEditItemName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingName) return;
        var text = TxbEditItemName.Text.Trim();
        if (string.IsNullOrEmpty(text) || text.Length < 2)
        {
            PopEditItemSuggestions.IsOpen = false;
            return;
        }

        var matches = _nameToIds
            .Where(kvp => kvp.Key.Contains(text, StringComparison.OrdinalIgnoreCase))
            .SelectMany(kvp => kvp.Value.Select(itemId => new { Id = itemId, Name = kvp.Key }))
            .Take(15)
            .ToList();

        if (matches.Count == 0)
        {
            PopEditItemSuggestions.IsOpen = false;
            return;
        }

        LstEditItemSuggestions.ItemsSource = matches.Select(m => $"{m.Id} - {m.Name}").ToList();
        PopEditItemSuggestions.IsOpen = true;
    }

    void TxbEditItemName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && LstEditItemSuggestions.Items.Count > 0)
        {
            LstEditItemSuggestions.Focus();
            LstEditItemSuggestions.SelectedIndex = 0;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            PopEditItemSuggestions.IsOpen = false;
            e.Handled = true;
        }
    }

    void LstEditItemSuggestions_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LstEditItemSuggestions.SelectedItem is string selected)
        {
            var parts = selected.Split(new[] { " - " }, 2, StringSplitOptions.None);
            if (parts.Length == 2 && int.TryParse(parts[0], out int id))
            {
                _isUpdatingName = true;
                TxbEditItemId.Text = id.ToString();
                TxbEditItemName.Text = parts[1];
                _isUpdatingName = false;
            }
            PopEditItemSuggestions.IsOpen = false;
        }
    }

    void BtnAdd_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected) { MessageBox.Show("请先连接数据库"); return; }

        try
        {
            var itemId = int.Parse(TxbAddItemId.Text);
            var price = long.Parse(TxbAddPrice.Text);
        }
        catch
        {
            MessageBox.Show("ItemId 和 Price 为必填项且必须是数字"); return;
        }

        var id = _allItems.Count > 0 ? _allItems.Max(i => i.Id) + 1 : 90000;

        var item = new MeretItem
        {
            Id              = id,
            ItemId          = int.Parse(TxbAddItemId.Text),
            Price           = long.Parse(TxbAddPrice.Text),
            TabId           = int.TryParse(TxbAddTabId.Text, out var tabId) ? tabId : 10,
            Rarity          = GetComboTag(CmbAddRarity),
            CurrencyType    = GetComboTag(CmbAddCurrency),
            Quantity        = int.TryParse(TxbAddQty.Text, out var q) ? q : 1,
            BonusQuantity   = int.TryParse(TxbAddBonusQty.Text, out var bq) ? bq : 0,
            DurationInDays  = int.TryParse(TxbAddDuration.Text, out var dd) ? dd : 0,
            ParentId        = int.TryParse(TxbAddParentId.Text, out var pid) ? pid : 0,
            SalePrice       = long.TryParse(TxbAddSalePrice.Text, out var sp) ? sp : long.Parse(TxbAddPrice.Text),
            SaleTag         = int.TryParse(TxbAddSaleTag.Text, out var st) ? st : 0,
            SaleStartTime   = ParseTimestamp(TxbAddSaleStart.Text),
            SaleEndTime     = ParseTimestamp(TxbAddSaleEnd.Text),
            Banner          = TxbAddBanner.Text,
            BannerTag       = int.TryParse(TxbAddBannerTag.Text, out var bt) ? bt : 0,
            PromoName       = TxbAddPromoName.Text,
            PromoStartTime  = ParseTimestamp(TxbAddPromoStart.Text),
            PromoEndTime    = ParseTimestamp(TxbAddPromoEnd.Text),
            JobRequirement  = int.TryParse(TxbAddJobReq.Text, out var jr) ? jr : 4095,
            RequireMinLevel  = int.TryParse(TxbAddMinLevel.Text, out var minl) ? minl : 0,
            RequireMaxLevel  = int.TryParse(TxbAddMaxLevel.Text, out var maxl) ? maxl : 0,
            RestockUnavailable = ChkAddNoRestock.IsChecked ?? false,
            PcCafe          = ChkAddPcCafe.IsChecked ?? false,
            Giftable        = ChkAddGiftable.IsChecked ?? false,
            ShowSaleTime    = ChkAddShowSale.IsChecked ?? false,
        };

        _allItems.Add(item);
        if (!SaveToDb())
        {
            _allItems.Remove(item); // 回滚
            return;
        }
        RefreshData();
        ApplyFilter();

        MessageBox.Show($"添加成功！自动分配 Id={id}\n\n若想指定 Id，请在【列表】页双击该行编辑，或先在添加表单指定。",
                        "成功", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // ── Import / Export ─────────────────────────
    void BtnBrowseImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "CSV Files|*.csv|All Files|*.*", Title = "选择 CSV 文件" };
        if (dlg.ShowDialog() == true) TxbImportPath.Text = dlg.FileName;
    }

    void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected) { MessageBox.Show("请先连接数据库"); return; }
        var path = TxbImportPath.Text;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        { MessageBox.Show("请先选择有效的 CSV 文件"); return; }

        try
        {
            var lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length < 2) { MessageBox.Show("CSV 文件内容为空"); return; }

            var headers = ParseCsvLine(lines[0]).Select(h => h.ToLowerInvariant().Trim()).ToArray();
            var h = headers.Select((name, idx) => (name, idx)).ToDictionary(x => x.name, x => x.idx);

            int added = 0, skipped = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                var cols = ParseCsvLine(lines[i]);
                if (cols.Length < 5) continue;

                int id = GetInt(cols, h, "id", 0);
                int itemId = GetInt(cols, h, "itemid", 0);
                long price = GetLong(cols, h, "price", 0);
                if (id == 0 || itemId == 0 || price == 0) { skipped++; continue; }
                if (_allItems.Any(x => x.Id == id)) { skipped++; continue; }

                var item = new MeretItem
                {
                    Id              = id,
                    ItemId          = itemId,
                    Price           = price,
                    ParentId        = GetInt(cols, h, "parentid"),
                    TabId           = GetInt(cols, h, "tabid", 10),
                    Banner          = GetStr(cols, h, "banner"),
                    BannerTag       = GetInt(cols, h, "bannertag"),
                    Rarity          = GetInt(cols, h, "rarity", 1),
                    Quantity        = GetInt(cols, h, "quantity", 1),
                    BonusQuantity   = GetInt(cols, h, "bonusquantity"),
                    DurationInDays  = GetInt(cols, h, "durationindays"),
                    SaleTag         = GetInt(cols, h, "saletag"),
                    CurrencyType    = GetInt(cols, h, "currencytype", 1),
                    SalePrice       = GetLong(cols, h, "saleprice", price),
                    SaleStartTime   = GetLong(cols, h, "salestarttime"),
                    SaleEndTime     = GetLong(cols, h, "saleendtime"),
                    JobRequirement  = GetInt(cols, h, "jobrequirement", 4095),
                    RestockUnavailable = GetBool(cols, h, "restockunavailable"),
                    RequireMinLevel = GetInt(cols, h, "requireminlevel"),
                    RequireMaxLevel = GetInt(cols, h, "requiremaxlevel"),
                    RequireAchievementId   = GetInt(cols, h, "requireachievementid"),
                    RequireAchievementRank = GetInt(cols, h, "requireachievementrank"),
                    PcCafe          = GetBool(cols, h, "pccafe"),
                    Giftable        = GetBool(cols, h, "giftable"),
                    ShowSaleTime    = GetBool(cols, h, "showsaletime"),
                    PromoName       = GetStr(cols, h, "promoname"),
                    PromoStartTime  = GetLong(cols, h, "promostarttime"),
                    PromoEndTime    = GetLong(cols, h, "promoendtime"),
                };

                _allItems.Add(item);
                added++;
            }

            if (!SaveToDb())
            {
                MessageBox.Show("导入失败：无法保存到数据库", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            RefreshData();
            ApplyFilter();
            MessageBox.Show($"导入完成：新增 {added} 条，跳过 {skipped} 条", "导入结果", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("导入失败: " + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    void BtnBrowseExport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "CSV Files|*.csv", Title = "导出 CSV", FileName = "shop_export.csv" };
        if (dlg.ShowDialog() == true) TxbExportPath.Text = dlg.FileName;
    }

    void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected) { MessageBox.Show("请先连接数据库"); return; }
        var path = TxbExportPath.Text;
        if (string.IsNullOrEmpty(path)) { MessageBox.Show("请选择导出路径"); return; }

        try
        {
            var headers = "Id,ParentId,TabId,Banner,BannerTag,ItemId,Rarity,Quantity,BonusQuantity,DurationInDays,SaleTag,CurrencyType,Price,SalePrice,SaleStartTime,SaleEndTime,JobRequirement,RestockUnavailable,RequireMinLevel,RequireMaxLevel,RequireAchievementId,RequireAchievementRank,PcCafe,Giftable,ShowSaleTime,PromoName,PromoStartTime,PromoEndTime";
            var lines = new List<string> { headers };
            foreach (var item in _allItems.OrderBy(i => i.Id))
            {
                lines.Add($"{item.Id},{item.ParentId},{item.TabId},\"{item.Banner}\",{item.BannerTag},{item.ItemId},{item.Rarity},{item.Quantity},{item.BonusQuantity},{item.DurationInDays},{item.SaleTag},{item.CurrencyType},{item.Price},{item.SalePrice},{item.SaleStartTime},{item.SaleEndTime},{item.JobRequirement},{item.RestockUnavailable},{item.RequireMinLevel},{item.RequireMaxLevel},{item.RequireAchievementId},{item.RequireAchievementRank},{item.PcCafe},{item.Giftable},{item.ShowSaleTime},\"{item.PromoName}\",{item.PromoStartTime},{item.PromoEndTime}");
            }

            // UTF-8 with BOM for Excel compatibility
            var utf8Bom = new UTF8Encoding(true);
            File.WriteAllLines(path, lines, utf8Bom);
            MessageBox.Show($"导出成功：{_allItems.Count} 条商品\n路径：{path}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("导出失败: " + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ── Combo helper ─────────────────────────────
    static int GetComboTag(ComboBox cmb)
    {
        if (cmb.SelectedItem is ComboBoxItem ci && ci.Tag != null)
        {
            // Tag in XAML is string, parse to int
            if (int.TryParse(ci.Tag.ToString(), out int t)) return t;
        }
        return 0;
    }

    // ── Timestamp helper (YYYYMMDD → long) ───────
    static long ParseTimestamp(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        if (long.TryParse(s, out var v)) return v;
        if (int.TryParse(s, out var i))
        {
            // assume YYYYMMDD format
            return i;
        }
        return 0;
    }

    // ── CSV parser ────────────────────────────────
    static string[] ParseCsvLine(string line)
    {
        var result = new List<string>();
        bool inQuotes = false;
        var sb = new StringBuilder();
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else sb.Append(c);
        }
        result.Add(sb.ToString().Trim());
        return result.ToArray();
    }

    static int GetInt(string[] cols, Dictionary<string, int> h, string key, int def = 0)
        => h.TryGetValue(key, out var idx) && idx < cols.Length && int.TryParse(cols[idx], out var v) ? v : def;

    static long GetLong(string[] cols, Dictionary<string, int> h, string key, long def = 0)
        => h.TryGetValue(key, out var idx) && idx < cols.Length && long.TryParse(cols[idx], out var v) ? v : def;

    static string GetStr(string[] cols, Dictionary<string, int> h, string key)
        => h.TryGetValue(key, out var idx) && idx < cols.Length ? cols[idx] : "";

    static bool GetBool(string[] cols, Dictionary<string, int> h, string key)
        => h.TryGetValue(key, out var idx) && idx < cols.Length && bool.TryParse(cols[idx], out var v) && v;

    // ── Menu Event Handlers ───────────────────────
    void BtnMenuMarket_Click(object sender, RoutedEventArgs e)
    {
        SubMenuMarket.Visibility = Visibility.Visible;
        SubMenuUser.Visibility = Visibility.Collapsed;
        MainTab.SelectedIndex = 0; // 默认显示商品列表
        UpdateMenuButtonStyles(sender as Button);
    }

    void BtnSubMenuList_Click(object sender, RoutedEventArgs e)
    {
        MainTab.SelectedIndex = 0;
        UpdateSubMenuButtonStyles(sender as Button);
    }

    void BtnSubMenuAdd_Click(object sender, RoutedEventArgs e)
    {
        MainTab.SelectedIndex = 1;
        UpdateSubMenuButtonStyles(sender as Button);
    }

    void BtnSubMenuEdit_Click(object sender, RoutedEventArgs e)
    {
        MainTab.SelectedIndex = 2;
        UpdateSubMenuButtonStyles(sender as Button);
    }

    void BtnSubMenuImport_Click(object sender, RoutedEventArgs e)
    {
        MainTab.SelectedIndex = 3;
        UpdateSubMenuButtonStyles(sender as Button);
    }

    void BtnSubMenuExport_Click(object sender, RoutedEventArgs e)
    {
        MainTab.SelectedIndex = 3;
        UpdateSubMenuButtonStyles(sender as Button);
    }

    void UpdateMenuButtonStyles(Button? activeBtn)
    {
        BtnMenuMarket.Style = (Style)FindResource("BtnSecondary");
        if (activeBtn != null)
            activeBtn.Style = (Style)FindResource("BtnPrimary");
    }

    void UpdateSubMenuButtonStyles(Button? activeBtn)
    {
        // Reset all sub-menu buttons to secondary style
        BtnSubMenuList.Style = (Style)FindResource("BtnSecondary");
        BtnSubMenuAdd.Style = (Style)FindResource("BtnSecondary");
        BtnSubMenuEdit.Style = (Style)FindResource("BtnSecondary");
        BtnSubMenuImport.Style = (Style)FindResource("BtnSecondary");
        BtnSubMenuExport.Style = (Style)FindResource("BtnSecondary");
        
        if (activeBtn != null)
            activeBtn.Style = (Style)FindResource("BtnPrimary");
    }
}

// ────────────────────────────────────────────────
// MeretItem — view model
// ────────────────────────────────────────────────
public class MeretItem
{
    public bool IsSelected { get; set; }
    public int Id { get; set; }
    public int ParentId { get; set; }
    public int TabId { get; set; }
    public string Banner { get; set; } = "";
    public int BannerTag { get; set; }
    public int ItemId { get; set; }
    public int Rarity { get; set; }
    public int Quantity { get; set; }
    public int BonusQuantity { get; set; }
    public int DurationInDays { get; set; }
    public int SaleTag { get; set; }
    public int CurrencyType { get; set; }
    public long Price { get; set; }
    public long SalePrice { get; set; }
    public long SaleStartTime { get; set; } = 1726502400;
    public long SaleEndTime { get; set; } = 2704723200;
    public int JobRequirement { get; set; }
    public bool RestockUnavailable { get; set; }
    public int RequireMinLevel { get; set; }
    public int RequireMaxLevel { get; set; }
    public int RequireAchievementId { get; set; }
    public int RequireAchievementRank { get; set; }
    public bool PcCafe { get; set; }
    public bool Giftable { get; set; }
    public bool ShowSaleTime { get; set; }
    public string PromoName { get; set; } = "";
    public long PromoStartTime { get; set; }
    public long PromoEndTime { get; set; }

    public string CurrencyTypeStr => MainWindow.IsEnglish
        ? CurrencyType switch { 1 => "Meret", 2 => "Red Meret", _ => CurrencyType.ToString() }
        : CurrencyType switch { 1 => "蓝钻", 2 => "红钻", _ => CurrencyType.ToString() };
    public string SaleStartStr => SaleStartTime > 0 ? SaleStartTime.ToString() : "-";
    public string SaleEndStr => SaleEndTime > 0 ? SaleEndTime.ToString() : "-";

    public Dictionary<string, object?> ToDict() => new()
    {
        ["Id"]              = Id,
        ["ParentId"]        = ParentId,
        ["TabId"]           = TabId,
        ["Banner"]          = Banner,
        ["BannerTag"]       = BannerTag,
        ["ItemId"]          = ItemId,
        ["Rarity"]          = Rarity,
        ["Quantity"]        = Quantity,
        ["BonusQuantity"]   = BonusQuantity,
        ["DurationInDays"]  = DurationInDays,
        ["SaleTag"]         = SaleTag,
        ["CurrencyType"]    = CurrencyType,
        ["Price"]           = Price,
        ["SalePrice"]       = SalePrice,
        ["SaleStartTime"]   = SaleStartTime,
        ["SaleEndTime"]     = SaleEndTime,
        ["JobRequirement"]  = JobRequirement,
        ["RestockUnavailable"] = RestockUnavailable,
        ["RequireMinLevel"] = RequireMinLevel,
        ["RequireMaxLevel"] = RequireMaxLevel,
        ["RequireAchievementId"]   = RequireAchievementId,
        ["RequireAchievementRank"] = RequireAchievementRank,
        ["PcCafe"]          = PcCafe,
        ["Giftable"]        = Giftable,
        ["ShowSaleTime"]    = ShowSaleTime,
        ["PromoName"]       = PromoName,
        ["PromoStartTime"]  = PromoStartTime,
        ["PromoEndTime"]    = PromoEndTime,
    };
}
