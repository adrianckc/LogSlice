// Optional .NET Framework Windows desktop frontend. No third-party dependencies.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class Desk : Form {
    readonly TextBox path=new TextBox(), query=new TextBox();
    readonly NumericUpDown first=new NumericUpDown(), last=new NumericUpDown();
    readonly Label status=new Label();
    readonly Button browse=new Button(), search=new Button(), view=new Button(), export=new Button(), verify=new Button(), cancel=new Button();
    readonly CheckBox include=new CheckBox();
    readonly DataGridView grid=new DataGridView();
    readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=2097152 };
    readonly string cli=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"logslice.exe");
    Process active; string digest=null; bool busy=false;
    static string Quote(string value) {
        // Standard MSVCRT argument convention, including quotes and trailing backslashes.
        var s=new StringBuilder("\"");int slashes=0;
        foreach(char c in value) {
            if(c=='\\'){slashes++;continue;}
            s.Append('\\',c=='"'?slashes*2+1:slashes);s.Append(c);slashes=0;
        }
        return s.Append('\\',slashes*2).Append('"').ToString();
    }
    public Desk() {
        Text="LogSlice | Local log viewer";MinimumSize=new Size(720,490);Size=new Size(930,600);
        Font=new Font("Segoe UI",10);StartPosition=FormStartPosition.CenterScreen;
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(16), ColumnCount=1, RowCount=7 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(var h in new int[]{33,34,38,-1,34,38,38}) layout.RowStyles.Add(h<0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,h));
        Controls.Add(layout);
        layout.Controls.Add(new Label{Text="LogSlice  /  SINGLE-FILE INSPECTION",AutoSize=true,Font=new Font(Font,FontStyle.Bold)},0,0);
        var src=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};src.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));src.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));layout.Controls.Add(src,0,1);
        path.Dock=DockStyle.Fill;path.ReadOnly=true;src.Controls.Add(path,0,0);browse.Text="Choose log…";browse.Dock=DockStyle.Fill;src.Controls.Add(browse,1,0);
        var q=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3};q.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));q.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));q.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,95));layout.Controls.Add(q,0,2);
        query.Dock=DockStyle.Fill;query.MaxLength=4096;q.Controls.Add(query,0,0);search.Text="Find literal";search.Dock=DockStyle.Fill;q.Controls.Add(search,1,0);cancel.Text="Cancel";cancel.Dock=DockStyle.Fill;q.Controls.Add(cancel,2,0);
        grid.Dock=DockStyle.Fill;grid.ReadOnly=true;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.RowHeadersVisible=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.MultiSelect=true;
        grid.ClipboardCopyMode=DataGridViewClipboardCopyMode.Disable;grid.AutoGenerateColumns=false;
        string[] heads={"Line","Byte start","Byte end","Hit","Preview (240 chars)"};foreach(string h in heads){int i=grid.Columns.Add("c"+grid.Columns.Count,h);grid.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;}
        grid.Columns[0].Width=70;grid.Columns[1].Width=90;grid.Columns[2].Width=90;grid.Columns[3].Width=42;grid.Columns[4].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;layout.Controls.Add(grid,0,3);
        var range=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};
        foreach(var n in new NumericUpDown[]{first,last}){n.Minimum=1;n.Maximum=1000000000000000000M;n.Width=105;n.Value=1;}
        range.Controls.Add(new Label{Text="Lines",AutoSize=true});range.Controls.Add(first);range.Controls.Add(new Label{Text="to",AutoSize=true});range.Controls.Add(last);view.Text="Preview range";view.AutoSize=true;range.Controls.Add(view);layout.Controls.Add(range,0,4);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};include.Text="Include exact text";include.AutoSize=true;actions.Controls.Add(include);export.Text="Save receipt…";export.AutoSize=true;actions.Controls.Add(export);verify.Text="Verify receipt…";verify.AutoSize=true;actions.Controls.Add(verify);layout.Controls.Add(actions,0,5);
        status.Dock=DockStyle.Fill;status.Text="Choose a stable UTF-8 log. No indexing, history or network.";layout.Controls.Add(status,0,6);
        first.ValueChanged+=delegate{InvalidateSelection();};last.ValueChanged+=delegate{InvalidateSelection();};
        browse.Click+=delegate{using(var d=new OpenFileDialog{Filter="All files (*.*)|*.*",CheckFileExists=true})if(d.ShowDialog()==DialogResult.OK){path.Text=d.FileName;grid.Rows.Clear();InvalidateSelection();status.Text="Enter a literal or choose a line range.";RefreshButtons();}};
        search.Click+=async delegate{await Search();};view.Click+=async delegate{await Preview();};
        query.KeyDown+=async (o,e)=>{if(e.KeyCode==Keys.Enter && search.Enabled){e.SuppressKeyPress=true;await Search();}};
        cancel.Click+=delegate{Stop();};FormClosing+=delegate{Stop();};
        grid.CellDoubleClick+=(o,e)=>{if(e.RowIndex>=0){decimal line=Convert.ToDecimal(grid.Rows[e.RowIndex].Cells[0].Value);first.Value=line;last.Value=line;}};
        export.Click+=async delegate{if(digest==null)return;using(var d=new SaveFileDialog{Filter="Receipt (*.json)|*.json",FileName="slice.receipt.json",AddExtension=true})if(d.ShowDialog()==DialogResult.OK)await Save(d.FileName);};
        verify.Click+=async delegate{using(var d=new OpenFileDialog{Filter="Receipt (*.json)|*.json|All files|*.*"})if(d.ShowDialog()==DialogResult.OK)await Verify(d.FileName);};
        RefreshButtons();
    }
    void InvalidateSelection(){digest=null;RefreshButtons();}
    void RefreshButtons(){
        bool selected=path.Text.Length>0;
        browse.Enabled=!busy;search.Enabled=view.Enabled=verify.Enabled=!busy&&selected;export.Enabled=!busy&&selected&&digest!=null;
        query.Enabled=include.Enabled=first.Enabled=last.Enabled=!busy;cancel.Enabled=busy;
    }
    void Stop(){try{if(active!=null&&!active.HasExited)active.Kill();}catch(InvalidOperationException){}}
    async Task<Dictionary<string,object>> Call(string input,params string[] argv){
        if(busy)throw new InvalidOperationException("An operation is already running.");
        busy=true;RefreshButtons();status.Text="Reading locally…";
        try {
            var info=new ProcessStartInfo{ FileName=cli,Arguments=string.Join(" ",argv.Select(Quote)),UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8 };
            using(var p=new Process{StartInfo=info}){
                active=p;p.Start();
                var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
                if(input!=null){byte[] data=new UTF8Encoding(false).GetBytes(input);await p.StandardInput.BaseStream.WriteAsync(data,0,data.Length);}
                p.StandardInput.Close();
                await Task.WhenAll(stdout,stderr);
                await Task.Run((Action)p.WaitForExit);
                if(p.ExitCode!=0)throw new InvalidOperationException(stderr.Result.Trim().Length>0?stderr.Result.Trim():"Operation cancelled or interrupted.");
                return json.Deserialize<Dictionary<string,object>>(stdout.Result);
            }
        }finally{active=null;busy=false;if(!IsDisposed)RefreshButtons();}
    }
    void Rows(Dictionary<string,object> r){
        grid.Rows.Clear();foreach(var o in (System.Collections.IEnumerable)r["rows"]){
            var row=(Dictionary<string,object>)o;
            string preview=SafeDisplay((string)row["preview"])+(Convert.ToBoolean(row["preview_clipped"])?" […]":"");
            grid.Rows.Add(row["line"],row["byte_start"],row["byte_end"],Convert.ToBoolean(row["matched"])?"●":"",preview);
        }
    }
    static string SafeDisplay(string text){
        var b=new StringBuilder();foreach(char c in text){
            if(char.IsControl(c)|| (c>=0x2028&&c<=0x202e)||(c>=0x2066&&c<=0x2069)||c==0x061c||c==0x200e||c==0x200f||c==0xfeff)b.AppendFormat("\\u{0:x4}",(int)c);else b.Append(c);
        }return b.ToString();
    }
    async Task Search(){
        try{InvalidateSelection();grid.Rows.Clear();var r=await Call(query.Text,"search-stdin",path.Text,"--limit","20","--context","1");Rows(r);status.Text=String.Format("{0} reported matches; {1}/{2} bytes read. Double-click a row to select it.",r["matched_lines"],r["bytes_scanned"],r["source_bytes"]);}
        catch(Exception e){if(!IsDisposed)status.Text=e.Message;}
    }
    async Task Preview(){
        try{InvalidateSelection();grid.Rows.Clear();var r=await Call(null,"view",path.Text,first.Value.ToString(CultureInfo.InvariantCulture),last.Value.ToString(CultureInfo.InvariantCulture));Rows(r);digest=(string)r["range_sha256"];RefreshButtons();status.Text="Range previewed. Saving omits content unless Include exact text is checked.";}
        catch(Exception e){if(!IsDisposed)status.Text=e.Message;}
    }
    async Task Save(string file){
        try{
            var args=new List<string>{"export",path.Text,first.Value.ToString(CultureInfo.InvariantCulture),last.Value.ToString(CultureInfo.InvariantCulture),digest,file};if(include.Checked)args.Add("--include-text");
            var r=await Call(null,args.ToArray());status.Text=Convert.ToBoolean(r["text_included"])?"Receipt saved with exact selected text. Review before sharing.":"Receipt saved without log text or paths.";
        }catch(Exception e){if(!IsDisposed)status.Text=e.Message;}
    }
    async Task Verify(string file){try{await Call(null,"verify",path.Text,file);status.Text="Verified: whole file, selected bytes and coordinates match.";}catch(Exception e){if(!IsDisposed)status.Text=e.Message;}}
    // Synthetic-only, no visible form. Exercise controls and all four operations via real child processes.
    public async Task Smoke(string folder){
        string input=Path.Combine(folder,"本機 smoke & test.log");string receipt=Path.Combine(folder,"smoke receipt.json");
        if(File.Exists(input)||File.Exists(receipt))throw new IOException("Use an empty test directory.");
        string token="demo \"needle\"";File.WriteAllText(input,"one\r\n"+token+"\r\nthree",new UTF8Encoding(false));path.Text=input;query.Text=token;
        await Search();if(grid.Rows.Count!=3)throw new Exception("search/render: "+status.Text);
        first.Value=2;last.Value=2;await Preview();if(digest==null||grid.Rows.Count!=1||!export.Enabled)throw new Exception("view: "+status.Text);
        await Save(receipt);if(!File.Exists(receipt)||File.ReadAllText(receipt).Contains("needle"))throw new Exception("save: "+status.Text);
        await Verify(receipt);if(!status.Text.StartsWith("Verified:"))throw new Exception("verify: "+status.Text);
        last.Value=3;if(export.Enabled)throw new Exception("stale preview guard");
    }
    [STAThread] public static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var w=new Desk()){
            if(args.Length==2&&args[0]=="--smoke"){
                // Pump the UI synchronization context, but never show a window.
                try{var t=w.Smoke(args[1]);while(!t.IsCompleted){Application.DoEvents();System.Threading.Thread.Sleep(5);}t.GetAwaiter().GetResult();return 0;}
                catch(Exception ex){Console.Error.WriteLine(ex);return 2;}
            }
            if(args.Length!=0)return 2;Application.Run(w);return 0;
        }
    }
}
