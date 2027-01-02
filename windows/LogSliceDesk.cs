// Windows Forms client: bounded NDJSON worker, virtualized page and explicit review.
// This frontend never interprets log text as markup or invokes a shell.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class Desk : Form {
    const int PageSize=50;
    readonly TextBox path=new TextBox(), query=new TextBox(), selection=new TextBox(), reviewed=new TextBox();
    readonly Label state=new Label(), pageLabel=new Label(), sourceLabel=new Label(), brand=new Label(), rangePrompt=new Label();
    readonly Button browse=new ContrastButton(), find=new ContrastButton(), previous=new ContrastButton(), next=new ContrastButton(), chooseRows=new ContrastButton(), preview=new ContrastButton(), save=new ContrastButton(), check=new ContrastButton(), cancel=new ContrastButton();
    readonly CheckBox regex=new ContrastCheckBox(), ignoreCase=new ContrastCheckBox(), include=new ContrastCheckBox(), fastPages=new ContrastCheckBox();
    readonly Button language=new ContrastButton(), theme=new ContrastButton();bool zh,dark;
    readonly ProgressBar progress=new ProgressBar();
    readonly DataGridView grid=new DataGridView();
    readonly List<Dictionary<string,object>> rows=new List<Dictionary<string,object>>();
    sealed class ContrastButton:Button {
        public bool DarkMode;
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(DarkMode&&!Enabled){
                using(var fill=new SolidBrush(Color.FromArgb(39,52,70)))e.Graphics.FillRectangle(fill,ClientRectangle);
                using(var border=new Pen(Color.FromArgb(100,123,151)))e.Graphics.DrawRectangle(border,0,0,Math.Max(0,Width-1),Math.Max(0,Height-1));
                TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Color.FromArgb(175,190,209),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            }
        }
    }
    // The native disabled label can be nearly black on the dark palette. Keep
    // the native glyph and behavior; only paint the disabled dark label ourselves.
    sealed class ContrastCheckBox:CheckBox {
        public bool DarkMode;
        public static readonly Color DisabledText=Color.FromArgb(175,190,209);
        public static bool UseDarkDisabledPaint(bool darkMode,bool enabled,bool highContrast){return darkMode&&!enabled&&!highContrast;}
        protected override void OnPaint(PaintEventArgs e){
            if(!UseDarkDisabledPaint(DarkMode,Enabled,SystemInformation.HighContrast)){base.OnPaint(e);return;}
            using(var fill=new SolidBrush(BackColor))e.Graphics.FillRectangle(fill,ClientRectangle);
            var state=Checked?System.Windows.Forms.VisualStyles.CheckBoxState.CheckedDisabled:System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled;
            Size glyph=CheckBoxRenderer.GetGlyphSize(e.Graphics,state);
            int x=Padding.Left+1,y=Math.Max(0,(Height-glyph.Height)/2);
            CheckBoxRenderer.DrawCheckBox(e.Graphics,new Point(x,y),state);
            int left=x+glyph.Width+Math.Max(3,glyph.Width/4);
            var text=new Rectangle(left,0,Math.Max(0,Width-left-Padding.Right),Height);
            TextRenderer.DrawText(e.Graphics,Text,Font,text,DisabledText,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
        }
    }
    sealed class Page {public List<Dictionary<string,object>> Rows;public long Total;public bool More;public string Label,SourceLabel;}
    readonly Dictionary<long,Page> pagesCache=new Dictionary<long,Page>();
    readonly Queue<long> cacheOrder=new Queue<long>();
    Font hitFont;
    long maxChildPeak;int measuredChildren;
    [StructLayout(LayoutKind.Sequential)]
    struct PMemory { public uint Size,Faults;public UIntPtr PeakWorkingSet,WorkingSet,PeakPaged,Paged,PeakNonPaged,NonPaged,PageFile,PeakPageFile; }
    [DllImport("psapi.dll",SetLastError=true)] static extern bool GetProcessMemoryInfo(IntPtr handle,out PMemory counters,uint size);
    void MeasureChild(IntPtr handle){PMemory m;uint n=(uint)Marshal.SizeOf(typeof(PMemory));if(handle!=IntPtr.Zero&&GetProcessMemoryInfo(handle,out m,n)){maxChildPeak=Math.Max(maxChildPeak,(long)m.PeakWorkingSet.ToUInt64());measuredChildren++;}}

    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=4194304,RecursionLimit=64};
    readonly string cli=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"logslice.exe");
    Process active,scanSession; Task<string> sessionError;
    bool busy,cancelled,publishing,hasMore,captureOnly,sessionCleanupBlocked;
    long skip,total; string sourceStamp,reviewToken,sessionPath,sessionQuery;
    bool sessionRegex,sessionIgnore;int sessionStarts,sessionClosed,sessionRequests;long sessionPeak;
    const int SessionRequestLimit=32768;
    long searchGeneration;
    protected override bool ShowWithoutActivation {get{return captureOnly;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;if(captureOnly)p.ExStyle|=0x08000000;return p;}}
    static string Quote(string value){
        // MSVCRT argument quoting, including embedded quotes and trailing backslashes.
        var b=new StringBuilder("\"");int slashes=0;
        foreach(char c in value){if(c=='\\'){slashes++;continue;}b.Append('\\',c=='"'?slashes*2+1:slashes);b.Append(c);slashes=0;}
        return b.Append('\\',slashes*2).Append('"').ToString();
    }
    static Button Btn(Button b,string text){b.Text=text;b.UseMnemonic=false;b.AutoSize=true;b.MinimumSize=new Size(85,28);return b;}
    static Label LabelText(string s){return new Label{Text=s,AutoSize=true,Margin=new Padding(4,7,3,3)};}
    static FlowLayoutPanel Flow(){return new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,AutoScroll=true};}
    public Desk(){
        Text="LogSlice "+Application.ProductVersion+" | Evidence viewer";Size=new Size(1160,810);MinimumSize=new Size(860,660);Font=new Font("Segoe UI",10);
        AutoScaleDimensions=new SizeF(96F,96F);AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterScreen;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=8};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,43));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        foreach(int h in new[]{45,50,45,45})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        Controls.Add(layout);
        var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1};header.RowStyles.Add(new RowStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,38));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,62));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,215));layout.Controls.Add(header,0,0);
        brand.Dock=DockStyle.Fill;brand.AutoSize=false;brand.Font=new Font(Font,FontStyle.Bold);brand.TextAlign=ContentAlignment.MiddleLeft;header.Controls.Add(brand,0,0);
        sourceLabel.Dock=DockStyle.Fill;sourceLabel.AutoSize=false;sourceLabel.TextAlign=ContentAlignment.MiddleRight;header.Controls.Add(sourceLabel,1,0);
        var prefs=Flow();prefs.Controls.Add(Btn(language,"繁體中文"));prefs.Controls.Add(Btn(theme,"Dark"));header.Controls.Add(prefs,2,0);
        var src=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};src.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));src.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,125));layout.Controls.Add(src,0,1);
        path.Dock=DockStyle.Fill;path.ReadOnly=true;path.TabStop=false;path.AccessibleName="Source file";src.Controls.Add(path,0,0);browse.Text="Choose log…";browse.Dock=DockStyle.Fill;src.Controls.Add(browse,1,0);
        var q=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};q.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));q.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,405));layout.Controls.Add(q,0,2);
        query.Dock=DockStyle.Fill;query.MaxLength=4096;query.AccessibleName="Search query";q.Controls.Add(query,0,0);
        var toggles=Flow();regex.Text="Regex";ignoreCase.Text="Ignore case";regex.AutoSize=ignoreCase.AutoSize=true;toggles.Controls.Add(regex);toggles.Controls.Add(ignoreCase);toggles.Controls.Add(Btn(find,"Search"));toggles.Controls.Add(Btn(cancel,"Cancel"));q.Controls.Add(toggles,1,0);
        var split=new SplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,SplitterWidth=6};layout.Controls.Add(split,0,3);
        grid.Dock=DockStyle.Fill;grid.VirtualMode=true;grid.ReadOnly=true;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.RowHeadersVisible=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.MultiSelect=true;grid.ClipboardCopyMode=DataGridViewClipboardCopyMode.Disable;grid.AccessibleName="Search results";
        string[] cols={"Line","Byte start","Byte end","Match byte","Hit","Preview (hit centered)"};
        foreach(string c in cols){int i=grid.Columns.Add("c"+grid.Columns.Count,c);grid.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;}
        for(int i=0;i<4;i++)grid.Columns[i].Width=i==0?80:105;grid.Columns[4].Width=48;grid.Columns[5].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
        split.Panel1.Controls.Add(grid);
        grid.CellValueNeeded+=(o,e)=>{if(e.RowIndex<rows.Count){var r=rows[e.RowIndex];switch(e.ColumnIndex){case 0:e.Value=r["line"];break;case 1:e.Value=r["byte_start"];break;case 2:e.Value=r["byte_end"];break;case 3:e.Value=r["match_byte_start"];break;case 4:e.Value=Convert.ToBoolean(r["page_hit"])?"●":Convert.ToBoolean(r["matched"])?"○":"";break;case 5:e.Value=(Convert.ToBoolean(r["clipped_left"])?"[…] ":"")+Safe((string)r["preview"],false)+(Convert.ToBoolean(r["clipped_right"])?" […]":"");break;}}};
        hitFont=new Font(grid.Font,FontStyle.Bold);grid.FontChanged+=delegate{var old=hitFont;hitFont=new Font(grid.Font,FontStyle.Bold);if(old!=null)old.Dispose();};Disposed+=delegate{CloseSession();hitFont.Dispose();};
        grid.CellFormatting+=(o,e)=>{if(e.RowIndex>=0&&e.RowIndex<rows.Count&&Convert.ToBoolean(rows[e.RowIndex]["page_hit"])) {e.CellStyle.Font=hitFont;e.CellStyle.BackColor=Night?Color.FromArgb(49,66,88):SystemInformation.HighContrast?SystemColors.Window:Color.FromArgb(227,240,252);}};
        reviewed.Dock=DockStyle.Fill;reviewed.ReadOnly=true;reviewed.Multiline=true;reviewed.ScrollBars=ScrollBars.Both;reviewed.WordWrap=false;reviewed.Font=new Font("Consolas",10);reviewed.AccessibleName="Exact reviewed range";reviewed.Text="Select line ranges and preview. Whole-file SHA-256 is checked before export.";
        split.Panel2.Controls.Add(reviewed);
        split.SizeChanged+=delegate{if(split.Height>160&&split.SplitterDistance<55)split.SplitterDistance=split.Height/2;};
        var pages=Flow();pages.Controls.Add(Btn(previous,"Previous"));pages.Controls.Add(Btn(next,"Next page"));fastPages.AutoSize=true;fastPages.Margin=new Padding(12,7,4,3);fastPages.Checked=false;pages.Controls.Add(fastPages);pageLabel.AutoSize=true;pageLabel.Margin=new Padding(8,7,3,3);pages.Controls.Add(pageLabel);layout.Controls.Add(pages,0,4);
        var range=Flow();rangePrompt.AutoSize=true;rangePrompt.Margin=new Padding(4,7,3,3);range.Controls.Add(rangePrompt);selection.Width=200;selection.MaxLength=1024;selection.AccessibleName="Line ranges";range.Controls.Add(selection);range.Controls.Add(Btn(chooseRows,"Use selected rows"));range.Controls.Add(Btn(preview,"Preview & hash"));layout.Controls.Add(range,0,5);
        var actions=Flow();include.Text="Include exact bytes/text";include.AutoSize=true;actions.Controls.Add(include);actions.Controls.Add(Btn(save,"Save receipt…"));actions.Controls.Add(Btn(check,"Verify receipt…"));layout.Controls.Add(actions,0,6);
        var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,160));state.Dock=DockStyle.Fill;state.Text="Stable local UTF-8 or BOM UTF-16 source. No history or uploads.";bottom.Controls.Add(state,0,0);progress.Dock=DockStyle.Fill;progress.Maximum=1000;bottom.Controls.Add(progress,1,0);layout.Controls.Add(bottom,0,7);
        query.TextChanged+=delegate{ResetPage();};regex.CheckedChanged+=delegate{ResetPage();};ignoreCase.CheckedChanged+=delegate{ResetPage();};selection.TextChanged+=delegate{InvalidateReview();};
        fastPages.CheckedChanged+=delegate{ResetPage();state.Text=fastPages.Checked?T("Experimental session enabled. Search to build a bounded in-memory index.","已啟用實驗快頁。搜尋以建立有限記憶體索引。"):T("Standard full scans enabled. Start a new search.","已啟用標準完整掃描。請重新搜尋。");};
        path.TextChanged+=delegate{ResetPage();};
        browse.Click+=delegate{Browse();};
        language.Click+=delegate{zh=!zh;ApplyLanguage();ResetPage();state.Text=T("Language changed. Search or review again.","已切換語言，請重新搜尋或預覽。");};
        theme.Click+=delegate{dark=!dark;ApplyLanguage();ApplyTheme();};
        find.Click+=async delegate{await Search(0,true);};previous.Click+=async delegate{await Search(Math.Max(0,skip-PageSize),false);};next.Click+=async delegate{await Search(skip+PageSize,false);};
        query.KeyDown+=async (o,e)=>{if(e.KeyCode==Keys.Enter&&find.Enabled){e.SuppressKeyPress=true;await Search(0,true);}};
        KeyPreview=true;KeyDown+=async (o,e)=>{
            if(e.Control&&e.KeyCode==Keys.F&&!busy){query.Focus();e.SuppressKeyPress=true;}
            else if(e.Control&&e.KeyCode==Keys.O&&browse.Enabled){e.SuppressKeyPress=true;Browse();}
            else if(e.Control&&e.KeyCode==Keys.R&&preview.Enabled){e.SuppressKeyPress=true;await Preview();}
            else if(e.Control&&e.KeyCode==Keys.S&&save.Enabled){e.SuppressKeyPress=true;await SaveDialog();}
            else if(e.Control&&e.Shift&&e.KeyCode==Keys.V&&check.Enabled){e.SuppressKeyPress=true;await CheckDialog();}
            else if(e.KeyCode==Keys.Escape&&cancel.Enabled){e.SuppressKeyPress=true;Stop();}
            if(e.KeyCode==Keys.F3&&!busy){e.SuppressKeyPress=true;if(e.Shift&&previous.Enabled)await Search(Math.Max(0,skip-PageSize),false);else if(!e.Shift&&next.Enabled)await Search(skip+PageSize,false);}
        };
        grid.CellDoubleClick+=(o,e)=>{if(e.RowIndex>=0&&e.RowIndex<rows.Count)selection.Text=Convert.ToString(rows[e.RowIndex]["line"],CultureInfo.InvariantCulture);};
        chooseRows.Click+=delegate{ChooseRows();};
        preview.Click+=async delegate{await Preview();};
        save.Click+=async delegate{await SaveDialog();};
        check.Click+=async delegate{await CheckDialog();};
        cancel.Click+=delegate{Stop();};FormClosing+=(o,e)=>{if(busy){e.Cancel=true;if(!publishing)Stop();else state.Text=T("Finishing atomic publication; wait for the result.","正在安全發佈收據，請稍候。");}else if(!CloseSession()){e.Cancel=true;state.Text=T("Fast page worker did not stop; retry closing.","快頁程序未停止；請重試關閉。");}};ApplyLanguage();ApplyTheme();ResetPage();state.Text=T("Stable local UTF-8 or BOM UTF-16 source. No history or uploads.","使用穩定本機 UTF-8 或有 BOM 嘅 UTF-16 檔案。不儲存歷史或上載資料。");RefreshButtons();
    }
    string T(string en,string hk){return zh?hk:en;}
    bool Night {get{return dark&&!SystemInformation.HighContrast;}}
    void LocalButton(Button b,string en,string hk){b.Text=T(en,hk);b.AccessibleName=b.Text;}
    void ApplyLanguage(){
        Text="LogSlice "+Application.ProductVersion+T(" | Evidence viewer"," | 證據檢視");
        brand.Text=T("LOGSLICE   /   LOCAL EVIDENCE","LOGSLICE ／ 本機證據");
        LocalButton(language,"繁體中文","English");LocalButton(theme,dark?"Light":"Dark",dark?"淺色":"深色");
        LocalButton(browse,"Choose log…","選擇日誌…");LocalButton(find,"Search","搜尋");LocalButton(cancel,"Cancel","取消");
        LocalButton(previous,"Previous","上一頁");LocalButton(next,"Next page","下一頁");
        LocalButton(chooseRows,"Use selected rows","使用所選行");LocalButton(preview,"Preview & hash","預覽及計算雜湊");
        LocalButton(save,"Save receipt…","儲存收據…");LocalButton(check,"Verify receipt…","驗證收據…");
        fastPages.Text=T("Fast pages (experimental)","快頁（實驗）");fastPages.AccessibleName=fastPages.Text;
        fastPages.AccessibleDescription=T("Opt-in bounded in-memory session. Every page rechecks source identity. Disable to use standard scans.","可選的有限記憶體工作階段。每頁核對來源身份，關閉即可使用標準掃描。");
        regex.Text=T("Regex","Regex");ignoreCase.Text=T("Ignore case","忽略大小寫");include.Text=T("Include exact bytes/text","包含原始 bytes／文字");
        foreach(var b in new[]{regex,ignoreCase,include})b.AccessibleName=b.Text;
        rangePrompt.Text=T("Lines (e.g. 2-4,8):","行號（如 2-4,8）：");
        path.AccessibleName=T("Source file","來源檔案");query.AccessibleName=T("Search query","搜尋字眼");
        selection.AccessibleName=T("Line ranges","所選行範圍");grid.AccessibleName=T("Search results","搜尋結果");
        reviewed.AccessibleName=T("Exact reviewed range","已預覽證據範圍");
        grid.AccessibleDescription=T("One row per line. Select rows or type non-overlapping ranges. Hit and raw-byte coordinates are shown.","每列代表一行，可選擇行或輸入不重疊範圍。顯示命中與原始 byte 位置。");
        browse.AccessibleDescription=T("Ctrl+O: choose a stable local source","Ctrl+O：選擇穩定本機來源");
        query.AccessibleDescription=T("Ctrl+F: focus search query. Enter: search.","Ctrl+F：搜尋輸入。Enter：搜尋。");
        preview.AccessibleDescription=T("Ctrl+R: review exact bytes and hash entire source","Ctrl+R：預覽原始 bytes 並計算整份來源雜湊");
        save.AccessibleDescription=T("Ctrl+S: publish a new receipt without overwriting","Ctrl+S：儲存新收據，不覆蓋已有檔案");
        check.AccessibleDescription=T("Ctrl+Shift+V: verify receipt against source","Ctrl+Shift+V：按來源檔驗證收據");
        previous.AccessibleDescription="Shift+F3";next.AccessibleDescription="F3";cancel.AccessibleDescription="Esc";
        string[] en={"Line","Byte start","Byte end","Match byte","Hit","Preview (hit centered)"};
        string[] hk={"行號","起始 byte","結束 byte","命中 byte","命中","預覽（以命中為中心）"};
        for(int i=0;i<grid.Columns.Count;i++)grid.Columns[i].HeaderText=zh?hk[i]:en[i];
    }
    void PaintTheme(Control c){
        Color back=Night?Color.FromArgb(25,31,40):SystemColors.Control;
        Color fore=Night?Color.FromArgb(232,237,244):SystemColors.ControlText;
        c.BackColor=back;c.ForeColor=fore;
        if(c is TextBox){
            c.BackColor=Night?Color.FromArgb(35,44,56):SystemColors.Window;
            c.ForeColor=Night?fore:SystemColors.WindowText;
        }else if(c is Button){
            var b=(Button)c;b.UseVisualStyleBackColor=!Night;b.FlatStyle=Night?FlatStyle.Flat:FlatStyle.Standard;
            b.BackColor=Night?Color.FromArgb(39,52,70):SystemColors.Control;
            b.FlatAppearance.BorderColor=Night?Color.FromArgb(100,123,151):SystemColors.ControlDark;var cb=b as ContrastButton;if(cb!=null){cb.DarkMode=Night;cb.Invalidate();}
        }else if(c is CheckBox){((CheckBox)c).UseVisualStyleBackColor=!Night;var cb=c as ContrastCheckBox;if(cb!=null){cb.DarkMode=Night;cb.Invalidate();}}
        foreach(Control child in c.Controls)PaintTheme(child);
    }
    void ApplyTheme(){
        PaintTheme(this);grid.EnableHeadersVisualStyles=false;
        Color bg=Night?Color.FromArgb(25,31,40):SystemColors.Window;
        Color fg=Night?Color.FromArgb(232,237,244):SystemColors.WindowText;
        grid.BackgroundColor=bg;grid.GridColor=Night?Color.FromArgb(64,78,94):SystemColors.ControlDark;
        grid.DefaultCellStyle.BackColor=bg;grid.DefaultCellStyle.ForeColor=fg;
        grid.DefaultCellStyle.SelectionBackColor=Night?Color.FromArgb(45,94,146):SystemColors.Highlight;
        grid.DefaultCellStyle.SelectionForeColor=Night?Color.White:SystemColors.HighlightText;
        grid.AlternatingRowsDefaultCellStyle.BackColor=Night?Color.FromArgb(32,41,52):SystemColors.Window;
        grid.AlternatingRowsDefaultCellStyle.ForeColor=fg;
        grid.ColumnHeadersDefaultCellStyle.BackColor=Night?Color.FromArgb(41,53,69):SystemColors.Control;
        grid.ColumnHeadersDefaultCellStyle.ForeColor=Night?fg:SystemColors.ControlText;
        grid.Invalidate();
    }
    void Browse(){
        using(var d=new OpenFileDialog{Title=T("Choose stable local log","選擇穩定本機日誌"),Filter=T("All files (*.*)|*.*","所有檔案 (*.*)|*.*"),CheckFileExists=true,RestoreDirectory=true,DereferenceLinks=false})
            if(d.ShowDialog(this)==DialogResult.OK){path.Text=d.FileName;ResetPage();state.Text=T("Enter a query, or set line ranges for exact review.","輸入搜尋字眼，或選擇行範圍預覽證據。");RefreshButtons();}
    }
    async Task SaveDialog(){
        if(reviewToken==null)return;
        using(var d=new SaveFileDialog{Title=T("Save new receipt","儲存新收據"),Filter=T("Receipt (*.json)|*.json","收據 (*.json)|*.json"),FileName="slice.receipt.json",AddExtension=true,RestoreDirectory=true,OverwritePrompt=false})
            if(d.ShowDialog(this)==DialogResult.OK)await Save(d.FileName);
    }
    async Task CheckDialog(){
        using(var d=new OpenFileDialog{Title=T("Verify receipt","驗證收據"),Filter=T("Receipt (*.json)|*.json|All files|*.*","收據 (*.json)|*.json|所有檔案|*.*"),RestoreDirectory=true,CheckFileExists=true,DereferenceLinks=false})
            if(d.ShowDialog(this)==DialogResult.OK)await Check(d.FileName);
    }
    static string Safe(string text,bool multiline){
        var b=new StringBuilder();foreach(char c in text){
            if(c=='\n'&&multiline){b.Append("\\n\r\n");continue;}
            if(c=='\r'&&multiline){b.Append("\\r");continue;}
            if(char.IsControl(c)||(c>=0x2028&&c<=0x202e)||(c>=0x2066&&c<=0x2069)||c==0x061c||c==0x200e||c==0x200f||c==0xfeff)b.AppendFormat("\\u{0:x4}",(int)c);else b.Append(c);
        }return b.ToString();
    }
    void InvalidateReview(){reviewToken=null;include.Checked=false;reviewed.Text=T("Selection not yet reviewed. Use Preview & hash.","尚未預覽。請按預覽及計算雜湊。");RefreshButtons();}
    void ResetPage(){searchGeneration++;if(busy&&!publishing)Stop();CloseSession();pagesCache.Clear();cacheOrder.Clear();sourceStamp=null;skip=total=0;hasMore=false;rows.Clear();grid.RowCount=0;pageLabel.Text=T("New search","新搜尋");sourceLabel.Text=path.Text.Length==0?T("No source selected","未選擇來源"):T("Source selected","已選擇來源");InvalidateReview();RefreshButtons();}
    void RefreshButtons(){
        bool selected=path.Text.Length>0,ready=!busy&&!sessionCleanupBlocked;
        browse.Enabled=!busy;find.Enabled=ready&&selected&&query.Text.Length>0;previous.Enabled=ready&&sourceStamp!=null&&skip>0;
        next.Enabled=ready&&sourceStamp!=null&&hasMore;preview.Enabled=ready&&selected&&selection.Text.Trim().Length>0;
        save.Enabled=ready&&reviewToken!=null;include.Enabled=save.Enabled;check.Enabled=ready&&selected;fastPages.Enabled=!busy;
        chooseRows.Enabled=!busy&&rows.Count>0;grid.Enabled=!busy;query.Enabled=regex.Enabled=ignoreCase.Enabled=selection.Enabled=!busy;
        cancel.Enabled=busy&&!publishing;language.Enabled=!busy;theme.Enabled=!busy;
    }
    void ChooseRows(){
        var numbers=grid.SelectedRows.Cast<DataGridViewRow>().Where(r=>r.Index<rows.Count).Select(r=>Convert.ToInt64(rows[r.Index]["line"])).Distinct().OrderBy(n=>n).ToArray();
        if(numbers.Length==0)return;var parts=new List<string>();long a=numbers[0],b=a;
        for(int i=1;i<numbers.Length;i++){if(numbers[i]==b+1)b=numbers[i];else{parts.Add(a==b?a.ToString():a+"-"+b);a=b=numbers[i];}}
        parts.Add(a==b?a.ToString():a+"-"+b);selection.Text=string.Join(",",parts);
    }
    void Stop(){if(publishing)return;cancelled=true;try{if(active!=null&&!active.HasExited)active.Kill();}catch(InvalidOperationException){}}
    static long N(Dictionary<string,object> x,string k){return Convert.ToInt64(x[k],CultureInfo.InvariantCulture);}
    void SetProgress(Dictionary<string,object> ev){
        if(ev.ContainsKey("source_bytes")&&ev.ContainsKey("bytes_scanned")){
            long bytes=N(ev,"bytes_scanned"),size=N(ev,"source_bytes");progress.Value=size==0?1000:Math.Max(0,Math.Min(1000,(int)((double)bytes/size*1000)));
            state.Text=String.Format(T("{0:N0} / {1:N0} bytes read; results provisional until complete","已讀取 {0:N0} / {1:N0} bytes，完成前只屬暫時結果"),bytes,size);
        }
    }
    async Task<Dictionary<string,object>> Child(string input,Action<Dictionary<string,object>> onEvent,params string[] args){
        if(busy)throw new InvalidOperationException("Another operation is running.");
        busy=true;cancelled=false;publishing=false;progress.Value=0;state.Text=T("Opening stable source…","正在開啟穩定來源…");RefreshButtons();
        var info=new ProcessStartInfo{FileName=cli,Arguments=string.Join(" ",args.Select(Quote)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        using(var p=new Process{StartInfo=info}){
            active=p;
            try{
                p.Start();IntPtr workerHandle=p.Handle;Task<string> err=p.StandardError.ReadToEndAsync();
                if(input!=null){byte[] data=new UTF8Encoding(false).GetBytes(input);await p.StandardInput.BaseStream.WriteAsync(data,0,data.Length);}
                p.StandardInput.Close();
                Dictionary<string,object> result=null;int events=0;string line;
                while((line=await p.StandardOutput.ReadLineAsync())!=null){
                    if(line.Length>4194304)throw new InvalidOperationException("Worker result exceeds limit");
                    var o=json.Deserialize<Dictionary<string,object>>(line);string kind=(string)o["event"];
                    if(kind=="progress")SetProgress(o);
                    else if(kind=="publishing"){publishing=true;state.Text=T("Publishing complete receipt (no overwrite)…","正在發佈完整收據（不覆蓋）…");RefreshButtons();}
                    else if(kind=="end"){if(result!=null)throw new InvalidOperationException("Duplicate final event");result=o;}
                    else if(kind=="result"){if(result!=null)throw new InvalidOperationException("Duplicate final event");result=(Dictionary<string,object>)o["result"];}
                    else if(onEvent!=null)onEvent(o);
                    if(++events%30==0)await Task.Yield();
                }
                await Task.Run((Action)p.WaitForExit);MeasureChild(workerHandle);string error=await err;
                if(cancelled)throw new OperationCanceledException("Cancelled; no complete result.");
                if(p.ExitCode!=0||result==null)throw new InvalidOperationException(error.Trim().Length>0?Safe(error.Trim(),false):"Worker did not return a complete result.");
                progress.Value=1000;return result;
            }finally{
                try{if(!p.HasExited){p.Kill();p.WaitForExit(500);}}catch(InvalidOperationException){}
                active=null;busy=false;publishing=false;if(!IsDisposed)RefreshButtons();
            }
        }
    }

    // The persistent worker is scoped to one exact source/query/options. Idle
    // workers have no source handle open. Closing stdin requests graceful EOF;
    // a bounded kill fallback never detaches an unaccounted live process.
    bool CloseSession(){
        var p=scanSession;if(p==null){sessionCleanupBlocked=false;return true;}
        try{
            if(!p.HasExited){
                try{p.StandardInput.Close();}catch(InvalidOperationException){}catch(IOException){}
                if(!p.WaitForExit(150)){p.Kill();p.WaitForExit(500);}
            }
            if(!p.HasExited){sessionCleanupBlocked=true;return false;}
        }catch(Exception){try{if(!p.HasExited){sessionCleanupBlocked=true;return false;}}catch(Exception){sessionCleanupBlocked=true;return false;}}
        scanSession=null;sessionError=null;sessionPath=null;sessionQuery=null;
        sessionCleanupBlocked=false;sessionClosed++;p.Dispose();return true;
    }
    async Task<Dictionary<string,object>> SessionPage(long offset,Action<Dictionary<string,object>> onEvent,string[] args,bool verifyOnly=false){
        if(busy||sessionCleanupBlocked)throw new InvalidOperationException("Fast page worker unavailable; restart search or turn off Fast pages.");
        busy=true;cancelled=false;publishing=false;progress.Value=0;
        state.Text=T(offset==0&&scanSession==null?"Opening initial full scan…":"Reading indexed page; rechecking source identity…",offset==0&&scanSession==null?"正在開始完整掃描…":"讀取快頁並重新核對來源身份…");
        RefreshButtons();
        bool success=false;
        try{
            bool first=scanSession==null;
            if(first){
                if(verifyOnly||offset!=0)throw new InvalidOperationException("Fast page session unavailable; start a new search.");
                var argv=(string[])args.Clone();argv[0]="scan-session-stdin";
                var info=new ProcessStartInfo{FileName=cli,Arguments=string.Join(" ",argv.Select(Quote)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
                var p=new Process{StartInfo=info};
                try{p.Start();}catch{p.Dispose();throw;}
                scanSession=p;sessionStarts++;sessionError=p.StandardError.ReadToEndAsync();
                sessionPath=path.Text;sessionQuery=query.Text;sessionRegex=regex.Checked;sessionIgnore=ignoreCase.Checked;
            }
            var worker=scanSession;
            if(worker.HasExited||sessionPath!=path.Text||sessionQuery!=query.Text||sessionRegex!=regex.Checked||sessionIgnore!=ignoreCase.Checked)
                throw new InvalidOperationException("Fast page source or query changed; start a new search.");
            active=worker;IntPtr handle=worker.Handle;
            string request=first?json.Serialize(new{query=query.Text}):verifyOnly?json.Serialize(new{verify=true}):json.Serialize(new{skip=offset});
            byte[] data=new UTF8Encoding(false).GetBytes(request+"\n");
            if(data.Length>SessionRequestLimit)throw new InvalidOperationException("Request exceeds the bounded session protocol.");
            sessionRequests++;
            await worker.StandardInput.BaseStream.WriteAsync(data,0,data.Length);
            await worker.StandardInput.BaseStream.FlushAsync();
            Dictionary<string,object> result=null;bool began=false;int events=0;string line;
            while((line=await worker.StandardOutput.ReadLineAsync())!=null){
                if(cancelled)throw new OperationCanceledException("Cancelled; no complete result.");
                if(line.Length>4194304)throw new InvalidOperationException("Worker result exceeds limit");
                var o=json.Deserialize<Dictionary<string,object>>(line);string kind=(string)o["event"];
                if(verifyOnly){
                    if(kind!="verified"||o.Count!=2||!(o["source_stamp"] is string))throw new InvalidOperationException("Invalid source verification");
                    result=o;break;
                }else if(kind=="begin"){
                    if(began)throw new InvalidOperationException("Duplicate session begin event");began=true;onEvent(o);
                }else if(kind=="row"){
                    if(!began)throw new InvalidOperationException("Session row preceded begin");onEvent(o);
                }else if(kind=="progress"){
                    if(!began||!first)throw new InvalidOperationException("Unexpected session progress");SetProgress(o);
                }else if(kind=="end"){
                    if(!began||!Convert.ToBoolean(o["scan_complete"])||N(o,"skip")!=offset
                        ||N(o,"bytes_scanned")!=N(o,"source_bytes"))
                        throw new InvalidOperationException("Incomplete or inconsistent session page");
                    result=o;break;
                }else throw new InvalidOperationException("Unexpected session event");
                if(++events%30==0)await Task.Yield();
            }
            if(cancelled)throw new OperationCanceledException("Cancelled; no complete result.");
            if(result==null){
                string error="";
                if(!worker.HasExited)await Task.Run(()=>worker.WaitForExit(500));
                if(worker.HasExited&&sessionError!=null)error=await sessionError;
                throw new InvalidOperationException(error.Trim().Length>0?Safe(error.Trim(),false):"Fast page worker did not complete; start a new search.");
            }
            MeasureChild(handle);PMemory m;uint sz=(uint)Marshal.SizeOf(typeof(PMemory));
            if(GetProcessMemoryInfo(handle,out m,sz))sessionPeak=Math.Max(sessionPeak,(long)m.PeakWorkingSet.ToUInt64());
            progress.Value=1000;success=true;return result;
        }finally{
            active=null;busy=false;publishing=false;if(!success)CloseSession();
            if(!IsDisposed)RefreshButtons();
        }
    }

    async Task Search(long offset,bool reset){
        if(busy)return;
        if(reset){searchGeneration++;CloseSession();pagesCache.Clear();cacheOrder.Clear();sourceStamp=null;skip=total=0;hasMore=false;}InvalidateReview();rows.Clear();grid.RowCount=0;pageLabel.Text=T("Scanning…","掃描中…");
        long generation=searchGeneration;bool indexed=fastPages.Checked;
        try{
            string expected=sourceStamp,newStamp=null;long selected=0;
            Page cached;
            if(sessionCleanupBlocked)throw new InvalidOperationException("Fast page worker did not stop; retry search or close.");
            if(!reset&&expected!=null&&pagesCache.TryGetValue(offset,out cached)){
                var info=indexed?await SessionPage(offset,null,null,true):await Child(null,null,"source-info",path.Text,"--events");
                if(generation!=searchGeneration||cancelled)throw new OperationCanceledException("Search superseded");
                if((string)info["source_stamp"]!=expected)throw new InvalidOperationException("Source changed; start a new search.");
                rows.AddRange(cached.Rows);grid.RowCount=rows.Count;skip=offset;total=cached.Total;hasMore=cached.More;pageLabel.Text=cached.Label;sourceLabel.Text=cached.SourceLabel;
                state.Text=T("Cached page; source metadata unchanged. Exact preview independently hashes whole source.","已使用快取頁；來源 metadata 未變。精確預覽仍會獨立計算整份來源雜湊。");
                return;
            }
            var argv=new List<string>{"scan-stdin",path.Text,"--skip",offset.ToString(CultureInfo.InvariantCulture),"--take",PageSize.ToString(CultureInfo.InvariantCulture),"--context","1"};
            if(regex.Checked)argv.Add("--regex");if(ignoreCase.Checked)argv.Add("--ignore-case");
            Action<Dictionary<string,object>> receive=e=>{
                if(generation!=searchGeneration||cancelled)throw new OperationCanceledException("Search superseded");
                if((string)e["event"]=="begin"){
                    newStamp=(string)e["source_stamp"];if(expected!=null&&expected!=newStamp)throw new InvalidOperationException("Source changed; start a new search.");
                    sourceLabel.Text=String.Format("{0}  •  {1:N0} bytes",(string)e["encoding"],N(e,"source_bytes"));
                }else if((string)e["event"]=="row"){
                    if(rows.Count>=PageSize*3)throw new InvalidOperationException("Result page exceeded bound");
                    var item=(Dictionary<string,object>)e["row"];rows.Add(item);if(Convert.ToBoolean(item["page_hit"]))selected++;
                    if(!indexed){grid.RowCount=rows.Count;pageLabel.Text=T("Provisional • ","暫時結果：")+selected+T(" hits"," 命中");}
                }
            };
            var r=fastPages.Checked?await SessionPage(offset,receive,argv.ToArray()):await Child(query.Text,receive,argv.ToArray());
            if(generation!=searchGeneration||cancelled)throw new OperationCanceledException("Search superseded");
            if(!Convert.ToBoolean(r["scan_complete"])||newStamp==null||(string)r["source_stamp"]!=newStamp||N(r,"skip")!=offset||N(r,"page_hits")!=selected)throw new InvalidOperationException("Incomplete scan");
            if(indexed)grid.RowCount=rows.Count;
            sourceStamp=newStamp;skip=N(r,"skip");total=N(r,"total_hits");hasMore=Convert.ToBoolean(r["has_more"]);
            pageLabel.Text=selected==0?T("0 page hits / ","本頁無命中／總數 ")+total: String.Format(T("Hits {0:N0}–{1:N0} of {2:N0}","命中 {0:N0}–{1:N0}／共 {2:N0}"),skip+1,skip+selected,total);
            state.Text=fastPages.Checked?T("Complete indexed session page. Preview exact evidence before export.","快頁完成。匯出前請預覽完整證據。"):T("Complete scan. Double-click or select rows, then preview exact evidence.","掃描完成。雙擊或選擇行，再預覽精確證據。");
            if(!pagesCache.ContainsKey(skip)){
                if(pagesCache.Count>=6)pagesCache.Remove(cacheOrder.Dequeue());
                cacheOrder.Enqueue(skip);
                pagesCache.Add(skip,new Page{Rows=new List<Dictionary<string,object>>(rows),Total=total,More=hasMore,Label=pageLabel.Text,SourceLabel=sourceLabel.Text});
            }
        }catch(Exception e){if(generation!=searchGeneration)return;CloseSession();pagesCache.Clear();cacheOrder.Clear();sourceStamp=null;hasMore=false;rows.Clear();grid.RowCount=0;pageLabel.Text=T("Incomplete","未完成");state.Text=cancelled?T("Cancelled; no complete result.","已取消，並無完整結果。"):(fastPages.Checked?T("Fast page incomplete. Start a new search or turn off Fast pages. ","快頁未完成。請重新搜尋或關閉快頁。 ")+Safe(e.Message,false):Safe(e.Message,false));}
        finally{RefreshButtons();}
    }
    async Task Preview(){
        InvalidateReview();
        try{
            var r=await Child(null,null,"preview-ranges",path.Text,selection.Text,"--events");
            if(sourceStamp!=null&&(string)r["source_stamp"]!=sourceStamp)throw new InvalidOperationException("Source changed since search; start a new search.");
            var sb=new StringBuilder();
            sb.AppendLine(String.Format(T("{0} | {1:N0} selected raw bytes","{0} | 選定 {1:N0} 原始 bytes"),r["encoding"],r["selected_bytes"]));
            sb.AppendLine(T("Whole source SHA-256: ","整份來源 SHA-256：")+r["source_sha256"]);sb.AppendLine(T("Control characters and line endings are shown as escapes.","控制字元同換行以跳脫文字顯示。"));
            foreach(var obj in (System.Collections.IEnumerable)r["ranges"]){
                var x=(Dictionary<string,object>)obj;var sel=(Dictionary<string,object>)x["selection"];var exact=(Dictionary<string,object>)x["exact"];
                sb.AppendLine(String.Format(T("\r\nLines {0}–{1} | bytes [{2}, {3})","\r\n行 {0}–{1} | bytes [{2}, {3})"),sel["first_line"],sel["last_line"],x["byte_start"],x["byte_end"]));
                sb.AppendLine(Safe((string)exact["decoded_text"],true));
            }
            reviewed.Text=sb.ToString();reviewToken=(string)r["preview_token"];state.Text=T("Whole source and exact selection reviewed. Receipt omits text by default.","已預覽精確範圍及整份來源。收據預設唔包含原文。");
        }catch(Exception e){if(fastPages.Checked)ResetPage();state.Text=Safe(e.Message,false);}
        finally{RefreshButtons();}
    }
    async Task Save(string file){
        try{
            var a=new List<string>{"seal",path.Text,selection.Text,reviewToken,file,"--events"};if(include.Checked)a.Add("--include-text");
            var r=await Child(null,null,a.ToArray());state.Text=Convert.ToBoolean(r["text_included"])?T("Receipt saved with exact bytes/text; review before sharing.","已儲存含原始 bytes／文字嘅收據，分享前請檢查。"):T("Receipt saved without path, query or text.","已儲存收據，無路徑、搜尋字眼或原文。");
        }catch(Exception e){if(fastPages.Checked)ResetPage();state.Text=Safe(e.Message,false);}
        finally{RefreshButtons();}
    }
    async Task Check(string file){
        try{var r=await Child(null,null,"check",path.Text,file,"--events");if(!(bool)r["verified"])throw new InvalidOperationException("Source not verified");state.Text=T("Verified: whole source, exact ranges and included bytes match. Not proof of origin.","已驗證：整份來源、精確範圍及包含嘅 bytes 相符。唔代表來源證明。");}
        catch(Exception e){if(fastPages.Checked)ResetPage();state.Text=Safe(e.Message,false);}
        finally{RefreshButtons();}
    }
    async Task SmokeKey(Keys key){
        // Dispatch through the same WinForms KeyDown route as the keyboard.
        // This is a hidden handler regression test, not physical key injection.
        var e=new KeyEventArgs(key);OnKeyDown(e);
        if(!e.SuppressKeyPress)throw new Exception("keyboard shortcut not handled: "+key.ToString());
        var elapsed=Stopwatch.StartNew();
        while(busy&&elapsed.Elapsed<TimeSpan.FromSeconds(15))await Task.Delay(5);
        if(busy)throw new Exception("keyboard operation did not finish");
    }
    void AssertDisabledDarkLabel(ContrastCheckBox control){
        if(SystemInformation.HighContrast)return;
        if(control.Enabled||!control.DarkMode)throw new Exception("disabled dark label test setup");
        control.CreateControl();
        using(var image=new Bitmap(control.Width,control.Height)){
            control.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
            int visiblePixels=0;int left=Math.Min(image.Width-1,Math.Max(20,image.Width/5));
            for(int y=0;y<image.Height;y++)for(int x=left;x<image.Width;x++){
                Color c=image.GetPixel(x,y);
                if(c.R>=145&&c.G>=155&&c.B>=165&&c.B>=c.R+12)visiblePixels++;
            }
            if(visiblePixels<12)throw new Exception("dark disabled checkbox label unreadable: "+control.Text);
        }
    }
    public async Task Smoke(string folder){
        string input=Path.Combine(folder,"本機 smoke & test.log"), receipt=Path.Combine(folder,"receipt.json"), exact=Path.Combine(folder,"exact.json");
        if(File.Exists(input)||File.Exists(receipt)||File.Exists(exact))throw new IOException("Use empty smoke directory.");
        string data=String.Join("\r\n",Enumerable.Range(1,56).Select(i=>i+" smoke \"NEEDLE\"").ToArray());
        File.WriteAllText(input,data,new UnicodeEncoding(false,true,true));path.Text=input;query.Text="needle";ignoreCase.Checked=true;
        await Search(0,true);if(total!=56||!hasMore||rows.Count!=51)throw new Exception("first page: "+state.Text);
        await SmokeKey(Keys.F3);if(total!=56||hasMore||rows.Count!=7||skip!=50)throw new Exception("second page: "+state.Text);
        var sw=Stopwatch.StartNew();
        await SmokeKey(Keys.Shift|Keys.F3);sw.Stop();double prevMs=sw.Elapsed.TotalMilliseconds;if(!state.Text.StartsWith("Cached page")||rows.Count!=51)throw new Exception("cached page: "+state.Text);
        sw.Restart();await SmokeKey(Keys.F3);sw.Stop();double nextMs=sw.Elapsed.TotalMilliseconds;if(!state.Text.StartsWith("Cached page")||rows.Count!=7)throw new Exception("cached next: "+state.Text);
        // Exercise actual GUI cache invalidation after same-size mutation with restored mtime.
        DateTime oldTime=File.GetLastWriteTimeUtc(input);long oldSize=new FileInfo(input).Length;
        File.WriteAllText(input,data.Replace("1 smoke","0 smoke"),new UnicodeEncoding(false,true,true));File.SetLastWriteTimeUtc(input,oldTime);
        if(new FileInfo(input).Length!=oldSize||File.GetLastWriteTimeUtc(input)!=oldTime)throw new Exception("restored-mtime fixture setup");
        await SmokeKey(Keys.Shift|Keys.F3);
        if(sourceStamp!=null||rows.Count!=0||!state.Text.Contains("Source changed"))throw new Exception("GUI cache stale mutation was accepted: "+state.Text);
        File.WriteAllText(input,data,new UnicodeEncoding(false,true,true));await Search(0,true);await SmokeKey(Keys.F3);

        selection.Text="51-52,55";await SmokeKey(Keys.Control|Keys.R);if(reviewToken==null||!save.Enabled||!reviewed.Text.Contains("55 smoke"))throw new Exception("preview: "+state.Text);
        await Save(receipt);if(!File.Exists(receipt)||File.ReadAllText(receipt).Contains("NEEDLE"))throw new Exception("digest save: "+state.Text);
        await Check(receipt);if(!state.Text.StartsWith("Verified:"))throw new Exception("verify: "+state.Text);
        include.Checked=true;await Save(exact);if(!File.Exists(exact)||!File.ReadAllText(exact).Contains("NEEDLE"))throw new Exception("exact save failed");
        File.WriteAllText(input,data.Replace("1 smoke","0 smoke"),new UnicodeEncoding(false,true,true));
        string stale=Path.Combine(folder,"stale.json");await Save(stale);if(File.Exists(stale))throw new Exception("stale review accepted");
        selection.Text="52";if(save.Enabled)throw new Exception("stale UI approval");
        if(new[]{browse,find,previous,next,chooseRows,preview,save,check,cancel,language,theme}.Any(c=>String.IsNullOrWhiteSpace(c.AccessibleName)||!c.TabStop))throw new Exception("missing accessible action or tab stop");
        zh=true;dark=true;ApplyLanguage();ApplyTheme();ResetPage();
        if(!browse.Text.Contains("選擇")||!grid.Columns[0].HeaderText.Contains("行")||!selection.AccessibleName.Contains("範圍"))throw new Exception("zh-HK labels");
        if(!SystemInformation.HighContrast&&grid.DefaultCellStyle.BackColor==SystemColors.Window)throw new Exception("dark palette did not apply");
        if(!ContrastCheckBox.UseDarkDisabledPaint(true,false,false)||ContrastCheckBox.UseDarkDisabledPaint(true,false,true)||ContrastCheckBox.UseDarkDisabledPaint(true,true,false)||ContrastCheckBox.UseDarkDisabledPaint(false,false,false))throw new Exception("checkbox paint mode selection");
        RefreshButtons();AssertDisabledDarkLabel((ContrastCheckBox)include);
        zh=false;ApplyLanguage();AssertDisabledDarkLabel((ContrastCheckBox)include);
        dark=false;ApplyTheme();ResetPage();
        if(((ContrastCheckBox)include).DarkMode)throw new Exception("light checkbox painting not restored");
        // Real GUI cancellation, using only an owned synthetic file. Stop the
        // actual child, clear provisional rows and ensure no completion label.
        string cancelledFile=Path.Combine(folder,"cancel-fixture.log");
        try{
            byte[] block=Encoding.ASCII.GetBytes(String.Concat(Enumerable.Repeat("HIT "+new string('z',1019)+"\n",1024).ToArray()));
            using(var f=new FileStream(cancelledFile,FileMode.CreateNew,FileAccess.Write))for(int i=0;i<128;i++)f.Write(block,0,block.Length);
            path.Text=cancelledFile;query.Text="HIT";var running=Search(0,true);
            if(!busy)throw new Exception("child did not start");
            await Task.Delay(1);if(!busy)throw new Exception("scan completed before cancellation test");
            sw.Restart();await SmokeKey(Keys.Escape);await running;sw.Stop();
            if(!state.Text.Contains("Cancelled")||grid.Rows.Count!=0||sourceStamp!=null)throw new Exception("GUI cancellation: "+state.Text);
            double cancelledMs=sw.Elapsed.TotalMilliseconds;
            long parent=Process.GetCurrentProcess().PeakWorkingSet64;
            if(measuredChildren<8||maxChildPeak==0)throw new Exception("child memory measure unavailable");
            File.WriteAllText(Path.Combine(folder,"metrics.json"),json.Serialize(new{keyboard_handler_dispatch_passed=true,cache_restored_mtime_invalidation_passed=true,accessible_action_names_and_tab_stops=true,bilingual_and_dark_palette_checks=true,disabled_dark_checkbox_native_bitmap_checked=!SystemInformation.HighContrast,light_and_high_contrast_paint_policy_checked=true,cached_previous_ms=prevMs,cached_next_ms=nextMs,cancel_ms=cancelledMs,parent_peak_working_set_bytes=parent,maximum_measured_child_peak_working_set_bytes=maxChildPeak,measured_children=measuredChildren,combined_individual_peaks_upper_bound_bytes=parent+maxChildPeak}));
        }finally{if(File.Exists(cancelledFile))File.Delete(cancelledFile);}

    }
    public async Task CaptureDemo(string folder,bool hk,bool night,int scale){
        zh=hk;dark=night;ApplyLanguage();ApplyTheme();ResetPage();
        if(scale==150){AutoScaleMode=AutoScaleMode.None;Scale(new SizeF(1.5F,1.5F));Font=new Font(Font.FontFamily,15F);brand.Font=new Font(Font,FontStyle.Bold);reviewed.Font=new Font("Consolas",15F);grid.RowTemplate.Height=34;grid.ColumnHeadersHeight=38;foreach(DataGridViewColumn c in grid.Columns)if(c.AutoSizeMode!=DataGridViewAutoSizeColumnMode.Fill)c.Width=(int)(c.Width*1.5F);}
        if(scale!=100&&scale!=150)throw new ArgumentOutOfRangeException("scale");
        string p=Path.Combine(folder,"synthetic-demo.log");
        if(File.Exists(p)||File.Exists(Path.Combine(folder,"demo.png")))throw new IOException("Use an empty capture folder.");
        File.WriteAllText(p,"08:03:00 INFO  synthetic fixture opened\r\n08:03:01 INFO  mock service accepted task 4\r\n08:03:02 WARN  synthetic queue threshold reached\r\n08:03:03 INFO  scheduled retry\r\n08:03:04 WARN  simulated retry delayed\r\n08:03:05 INFO  synthetic job complete",new UTF8Encoding(false));
        path.Text=p;query.Text="WARN";await Search(0,true);selection.Text="3,5";await Preview();
        if(total!=2||reviewToken==null)throw new Exception("Demo did not reach verified preview");
        // Sanitise only the displayed mock path before the hidden render.
        path.Text="synthetic-demo.log (example)";
        var virtualScreen=SystemInformation.VirtualScreen;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        Location=new Point(virtualScreen.Right+2000,virtualScreen.Bottom+2000);
        Show();Application.DoEvents();
        try{
            if(virtualScreen.IntersectsWith(Bounds))throw new InvalidOperationException("Offscreen render refused: would overlap a display.");
            PerformLayout();Application.DoEvents();
            using(var graphics=CreateGraphics()){
                File.WriteAllText(Path.Combine(folder,"layout.json"),json.Serialize(new{requested_simulated_percent=scale,actual_dpi_x=graphics.DpiX,width=Width,height=Height,brand=brand.Bounds.ToString(),brand_visible=brand.Visible,brand_text=brand.Text,source=sourceLabel.Bounds.ToString(),source_visible=sourceLabel.Visible,source_text=sourceLabel.Text,search=find.Bounds.ToString(),save=save.Bounds.ToString(),review=reviewed.Bounds.ToString()}));
            }
            using(var image=new Bitmap(Width,Height)){
                DrawToBitmap(image,new Rectangle(0,0,Width,Height));image.Save(Path.Combine(folder,"demo.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }finally{Hide();}

    }

    public async Task SessionSmoke(string folder,string cancelSource){
        var checks=new List<string>();
        Action<bool,string> demand=(ok,label)=>{if(!ok)throw new Exception(label+": "+state.Text);checks.Add(label);};
        string input=Path.Combine(folder,"owned-session.log"), other=Path.Combine(folder,"other-session.log");
        string data=String.Join("\r\n",Enumerable.Range(1,180).Select(i=>i+" HIT synthetic").ToArray());
        var enc=new UnicodeEncoding(false,true,true);
        if(File.Exists(input)||File.Exists(other))throw new IOException("Use empty smoke folder.");
        File.WriteAllText(input,data,enc);File.WriteAllText(other,data,enc);
        demand(!fastPages.Checked,"Fast pages default unchecked");
        demand(!String.IsNullOrWhiteSpace(fastPages.AccessibleName)&&fastPages.TabStop,"Fast pages accessible");
        path.Text=input;query.Text="HIT";fastPages.Checked=true;
        await Search(0,true);demand(sourceStamp!=null&&total==180&&rows.Count==51&&scanSession!=null,"first full page");
        int pid=scanSession.Id;
        await SmokeKey(Keys.F3);demand(skip==50&&total==180&&rows.Count==52&&scanSession!=null&&scanSession.Id==pid,"unseen next via same worker");
        await SmokeKey(Keys.Shift|Keys.F3);demand(skip==0&&rows.Count==51&&scanSession!=null&&scanSession.Id==pid&&pagesCache.Count==2&&state.Text.StartsWith("Cached page"),"revisit via verified session cache");
        DateTime mtime=File.GetLastWriteTimeUtc(input);long size=new FileInfo(input).Length;
        File.WriteAllText(input,data.Replace("1 HIT","0 HIT"),enc);File.SetLastWriteTimeUtc(input,mtime);
        demand(new FileInfo(input).Length==size&&File.GetLastWriteTimeUtc(input)==mtime,"same size restored mtime fixture");
        await Search(100,false);demand(sourceStamp==null&&rows.Count==0&&scanSession==null&&state.Text.Contains("Fast page incomplete"),"mutation rejects unseen page and clears worker");
        File.WriteAllText(input,data,enc);
        await Search(0,true);demand(scanSession!=null,"restart after changed source");
        query.Text="hit";demand(scanSession==null&&rows.Count==0&&sourceStamp==null,"refilter closes old worker");
        ignoreCase.Checked=true;await Search(0,true);demand(scanSession!=null&&total==180,"case-insensitive fresh session");
        regex.Checked=true;demand(scanSession==null&&rows.Count==0,"option change closes worker");
        await Search(0,true);demand(scanSession!=null,"regex fresh session");
        path.Text=other;demand(scanSession==null,"path change closes worker");
        ResetPage();path.Text=input;query.Text="HIT";regex.Checked=false;ignoreCase.Checked=false;await Search(0,true);demand(scanSession!=null,"original source fresh session");
        string backup=Path.Combine(folder,"previous-source.log");mtime=File.GetLastWriteTimeUtc(input);
        File.Move(input,backup);File.Copy(backup,input);File.SetLastWriteTimeUtc(input,mtime);
        await Search(50,false);demand(sourceStamp==null&&rows.Count==0&&scanSession==null,"identical replacement identity rejected");
        await Search(0,true);demand(scanSession!=null,"start after replacement");
        scanSession.Kill();scanSession.WaitForExit();
        await Search(50,false);demand(sourceStamp==null&&rows.Count==0&&scanSession==null&&state.Text.Contains("turn off Fast pages"),"worker failure explicit fallback, no stale output");
        fastPages.Checked=false;await Search(0,true);demand(sourceStamp!=null&&rows.Count==51&&scanSession==null,"explicit standard fallback works");
        fastPages.Checked=true;await Search(0,true);demand(scanSession!=null,"new opt-in after fallback");
        selection.Text="2-3,5";await Preview();demand(reviewToken!=null&&save.Enabled&&reviewed.Text.Contains("HIT"),"independent exact preview");
        string receipt=Path.Combine(folder,"digest.json"),exact=Path.Combine(folder,"exact.json");
        await Save(receipt);demand(File.Exists(receipt)&&!File.ReadAllText(receipt).Contains("HIT"),"default digest receipt omits text");
        await Check(receipt);demand(state.Text.StartsWith("Verified:"),"independent receipt checks");
        include.Checked=true;await Save(exact);demand(File.Exists(exact)&&File.ReadAllText(exact).Contains("HIT"),"explicit exact receipt includes text");
        File.WriteAllText(input,data.Replace("1 HIT","0 HIT"),enc);
        string stale=Path.Combine(folder,"stale.json");await Save(stale);
        demand(!File.Exists(stale)&&reviewToken==null&&scanSession==null&&rows.Count==0,"stale receipt blocked and session cleared");
        string malformed=Path.Combine(folder,"malformed.log");File.WriteAllBytes(malformed,new byte[]{72,73,84,10,255});
        path.Text=malformed;query.Text="HIT";await Search(0,true);
        demand(sourceStamp==null&&rows.Count==0&&scanSession==null,"late malformed bytes never complete");
        path.Text=cancelSource;query.Text="SPARSE_HIT";var running=Search(0,true);
        demand(busy,"initial cancellation worker active");Stop();await running;
        demand(cancelled&&rows.Count==0&&sourceStamp==null&&scanSession==null,"initial cancellation clears worker");
        await Search(0,true);demand(scanSession!=null&&total>100,"large source ready for page cancellation");
        var page=Search(50,false);demand(busy,"unseen cancellation worker active");Stop();await page;
        demand(cancelled&&rows.Count==0&&sourceStamp==null&&scanSession==null,"unseen cancellation clears worker");
        path.Text=input;query.Text="HIT";await Search(0,true);await Search(50,false);
        var oldTime=File.GetLastWriteTimeUtc(input);var oldBytes=File.ReadAllBytes(input);
        var changed=(byte[])oldBytes.Clone();changed[2]=(byte)(changed[2]=='X'?'Y':'X');File.WriteAllBytes(input,changed);File.SetLastWriteTimeUtc(input,oldTime);
        await Search(0,false);demand(sourceStamp==null&&rows.Count==0&&scanSession==null,"cached revisit rejects restored-mtime mutation");
        File.WriteAllBytes(input,oldBytes);
        await Search(0,true);await Search(50,false);oldTime=File.GetLastWriteTimeUtc(input);
        string secondBackup=Path.Combine(folder,"cached-previous.log");File.Move(input,secondBackup);File.Copy(secondBackup,input);File.SetLastWriteTimeUtc(input,oldTime);
        await Search(0,false);demand(sourceStamp==null&&rows.Count==0&&scanSession==null,"cached revisit rejects identical replacement");
        path.Text=cancelSource;query.Text="HIT";var superseded=Search(0,true);query.Text="other";await superseded;
        demand(sourceStamp==null&&rows.Count==0&&scanSession==null,"rapid refilter discards in-flight result");
        query.Text="HIT";var closingSearch=Search(0,true);var duringClose=new FormClosingEventArgs(CloseReason.UserClosing,false);OnFormClosing(duringClose);await closingSearch;
        demand(duringClose.Cancel&&sourceStamp==null&&rows.Count==0&&scanSession==null,"active form close cancels and clears result");
        path.Text=other;query.Text="HIT";await Search(0,true);demand(scanSession!=null,"idle worker for close event");
        var closing=new FormClosingEventArgs(CloseReason.UserClosing,false);OnFormClosing(closing);
        demand(!closing.Cancel&&scanSession==null&&!sessionCleanupBlocked,"actual idle FormClosing handler stops worker");
        demand(sessionStarts==sessionClosed,"all session workers accounted/exited");
        long parent=Process.GetCurrentProcess().PeakWorkingSet64;
        File.WriteAllText(Path.Combine(folder,"session-smoke.json"),json.Serialize(new{passed=checks.Count,checks=checks,sessionStarts=sessionStarts,sessionClosed=sessionClosed,sessionRequests=sessionRequests,parentPeak=parent,childPeak=maxChildPeak,sessionPeak=sessionPeak,conservativeConcurrentUpperBound=parent+maxChildPeak+sessionPeak}),new UTF8Encoding(false));
    }

    // Hidden GUI/controller benchmark: no Show(), no desktop interaction.
    public async Task PageBench(string mode,string specPath,string output){
        if(mode!="normal"&&mode!="session")throw new InvalidOperationException("benchmark mode");fastPages.Checked=mode=="session";
        var spec=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(specPath,Encoding.UTF8));
        path.Text=(string)spec["path"];query.Text=(string)spec["query"];
        regex.Checked=Convert.ToBoolean(spec["regex"]);ignoreCase.Checked=Convert.ToBoolean(spec["ignoreCase"]);
        var values=((System.Collections.IEnumerable)spec["offsets"]).Cast<object>().Select(x=>Convert.ToInt64(x,CultureInfo.InvariantCulture)).ToArray();
        var results=new List<object>();
        for(int i=0;i<values.Length;i++){
            var sw=Stopwatch.StartNew();await Search(values[i],i==0);sw.Stop();
            if(sourceStamp==null||skip!=values[i])throw new InvalidOperationException("GUI page failed: "+state.Text);
            results.Add(new{elapsedMs=sw.Elapsed.TotalMilliseconds,sourceStamp=sourceStamp,skip=skip,total=total,more=hasMore,
                sourceLabel=sourceLabel.Text,rows=new List<Dictionary<string,object>>(rows),state=state.Text});
        }
        if(!CloseSession()||sessionStarts!=sessionClosed)throw new InvalidOperationException("GUI benchmark worker cleanup failed");
        long parent=Process.GetCurrentProcess().PeakWorkingSet64;
        File.WriteAllText(output,json.Serialize(new{mode=mode,pages=results,parentPeak=parent,childPeak=maxChildPeak,
            combinedIndividualPeaks=parent+maxChildPeak,measuredChildren=measuredChildren,sessionPeak=sessionPeak,sessionStarts=sessionStarts,sessionClosed=sessionClosed,sessionRequests=sessionRequests}),new UTF8Encoding(false));
    }

    static void RunHidden(Desk window,Func<Task> action){
        Exception failure=null;using(var context=new ApplicationContext()){
            IntPtr handle=window.Handle;
            window.BeginInvoke((Action)(async ()=>{try{await action();}catch(Exception e){failure=e;}finally{context.ExitThread();}}));
            Application.Run(context);
        }
        if(failure!=null)throw failure;
    }
    [STAThread] public static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var w=new Desk()){
            if(args.Length==3&&args[0]=="--session-smoke"){
                try{RunHidden(w,()=>w.SessionSmoke(args[1],args[2]));return 0;}
                catch(Exception e){File.WriteAllText(Path.Combine(args[1],"session-smoke.error.txt"),e.ToString());return 2;}
            }
            if(args.Length==4&&args[0]=="--page-bench"){
                try{RunHidden(w,()=>w.PageBench(args[1],args[2],args[3]));return 0;}
                catch(Exception e){File.WriteAllText(args[3]+".error.txt",e.ToString());return 2;}
            }
            if((args.Length==2&&args[0]=="--smoke")||(args.Length>=2&&args.Length<=4&&args[0]=="--capture-demo")){
                try{w.captureOnly=args[0]=="--capture-demo";var t=args[0]=="--smoke"?w.Smoke(args[1]):w.CaptureDemo(args[1],args.Length>=3&&args[2]=="zh-dark",args.Length>=3&&args[2]=="zh-dark",args.Length>=4?Int32.Parse(args[3]):100);while(!t.IsCompleted){Application.DoEvents();System.Threading.Thread.Sleep(5);}t.GetAwaiter().GetResult();return 0;}
                catch(Exception ex){Console.Error.WriteLine(ex);return 2;}
            }
            if(args.Length!=0)return 2;Application.Run(w);return 0;
        }
    }
}
