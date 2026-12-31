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
    readonly Label state=new Label(), pageLabel=new Label(), sourceLabel=new Label();
    readonly Button browse=new Button(), find=new Button(), previous=new Button(), next=new Button(), chooseRows=new Button(), preview=new Button(), save=new Button(), check=new Button(), cancel=new Button();
    readonly CheckBox regex=new CheckBox(), ignoreCase=new CheckBox(), include=new CheckBox();
    readonly ProgressBar progress=new ProgressBar();
    readonly DataGridView grid=new DataGridView();
    readonly List<Dictionary<string,object>> rows=new List<Dictionary<string,object>>();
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
    Process active; bool busy,cancelled,publishing,hasMore,captureOnly; long skip,total; string sourceStamp,reviewToken;
    protected override bool ShowWithoutActivation {get{return captureOnly;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;if(captureOnly)p.ExStyle|=0x08000000;return p;}}
    static string Quote(string value){
        // MSVCRT argument quoting, including embedded quotes and trailing backslashes.
        var b=new StringBuilder("\"");int slashes=0;
        foreach(char c in value){if(c=='\\'){slashes++;continue;}b.Append('\\',c=='"'?slashes*2+1:slashes);b.Append(c);slashes=0;}
        return b.Append('\\',slashes*2).Append('"').ToString();
    }
    static Button Btn(Button b,string text){b.Text=text;b.AutoSize=true;b.MinimumSize=new Size(85,28);return b;}
    static Label LabelText(string s){return new Label{Text=s,AutoSize=true,Margin=new Padding(4,7,3,3)};}
    static FlowLayoutPanel Flow(){return new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true,AutoScroll=true};}
    public Desk(){
        Text="LogSlice "+Application.ProductVersion+" | Evidence viewer";Size=new Size(1160,810);MinimumSize=new Size(860,660);Font=new Font("Segoe UI",10);
        AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterScreen;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=8};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,39));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        foreach(int h in new[]{39,44,34,43})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        Controls.Add(layout);
        var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65));layout.Controls.Add(header,0,0);
        header.Controls.Add(new Label{Text="LOGSLICE   /   LOCAL EVIDENCE",Dock=DockStyle.Fill,Font=new Font(Font,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft},0,0);
        sourceLabel.Dock=DockStyle.Fill;sourceLabel.TextAlign=ContentAlignment.MiddleRight;sourceLabel.Text="No source selected";header.Controls.Add(sourceLabel,1,0);
        var src=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};src.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));src.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,125));layout.Controls.Add(src,0,1);
        path.Dock=DockStyle.Fill;path.ReadOnly=true;path.AccessibleName="Source file";src.Controls.Add(path,0,0);browse.Text="Choose log…";browse.Dock=DockStyle.Fill;src.Controls.Add(browse,1,0);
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
        hitFont=new Font(grid.Font,FontStyle.Bold);Disposed+=delegate{hitFont.Dispose();};
        grid.CellFormatting+=(o,e)=>{if(e.RowIndex>=0&&e.RowIndex<rows.Count&&Convert.ToBoolean(rows[e.RowIndex]["page_hit"])) {e.CellStyle.Font=hitFont;e.CellStyle.BackColor=Color.FromArgb(227,240,252);}};
        reviewed.Dock=DockStyle.Fill;reviewed.ReadOnly=true;reviewed.Multiline=true;reviewed.ScrollBars=ScrollBars.Both;reviewed.WordWrap=false;reviewed.Font=new Font("Consolas",10);reviewed.AccessibleName="Exact reviewed range";reviewed.Text="Select line ranges and preview. Whole-file SHA-256 is checked before export.";
        split.Panel2.Controls.Add(reviewed);
        split.SizeChanged+=delegate{if(split.Height>160&&split.SplitterDistance<55)split.SplitterDistance=split.Height/2;};
        var pages=Flow();pages.Controls.Add(Btn(previous,"Previous"));pages.Controls.Add(Btn(next,"Next page"));pageLabel.AutoSize=true;pageLabel.Margin=new Padding(8,7,3,3);pages.Controls.Add(pageLabel);layout.Controls.Add(pages,0,4);
        var range=Flow();range.Controls.Add(LabelText("Lines (e.g. 2-4,8):"));selection.Width=200;selection.MaxLength=1024;selection.AccessibleName="Line ranges";range.Controls.Add(selection);range.Controls.Add(Btn(chooseRows,"Use selected rows"));range.Controls.Add(Btn(preview,"Preview & hash"));layout.Controls.Add(range,0,5);
        var actions=Flow();include.Text="Include exact bytes/text";include.AutoSize=true;actions.Controls.Add(include);actions.Controls.Add(Btn(save,"Save receipt…"));actions.Controls.Add(Btn(check,"Verify receipt…"));layout.Controls.Add(actions,0,6);
        var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2};bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,160));state.Dock=DockStyle.Fill;state.Text="Stable local UTF-8 or BOM UTF-16 source. No history or uploads.";bottom.Controls.Add(state,0,0);progress.Dock=DockStyle.Fill;progress.Maximum=1000;bottom.Controls.Add(progress,1,0);layout.Controls.Add(bottom,0,7);
        query.TextChanged+=delegate{ResetPage();};regex.CheckedChanged+=delegate{ResetPage();};ignoreCase.CheckedChanged+=delegate{ResetPage();};selection.TextChanged+=delegate{InvalidateReview();};
        browse.Click+=delegate{using(var d=new OpenFileDialog{Filter="All files (*.*)|*.*",CheckFileExists=true})if(d.ShowDialog()==DialogResult.OK){path.Text=d.FileName;ResetPage();state.Text="Enter a query, or set line ranges for exact review.";RefreshButtons();}};
        find.Click+=async delegate{await Search(0,true);};previous.Click+=async delegate{await Search(Math.Max(0,skip-PageSize),false);};next.Click+=async delegate{await Search(skip+PageSize,false);};
        query.KeyDown+=async (o,e)=>{if(e.KeyCode==Keys.Enter&&find.Enabled){e.SuppressKeyPress=true;await Search(0,true);}};
        KeyPreview=true;KeyDown+=async (o,e)=>{
            if(e.Control&&e.KeyCode==Keys.F&&!busy){query.Focus();e.SuppressKeyPress=true;}
            if(e.KeyCode==Keys.F3&&!busy){e.SuppressKeyPress=true;if(e.Shift&&previous.Enabled)await Search(Math.Max(0,skip-PageSize),false);else if(!e.Shift&&next.Enabled)await Search(skip+PageSize,false);}
        };
        grid.CellDoubleClick+=(o,e)=>{if(e.RowIndex>=0&&e.RowIndex<rows.Count)selection.Text=Convert.ToString(rows[e.RowIndex]["line"],CultureInfo.InvariantCulture);};
        chooseRows.Click+=delegate{ChooseRows();};
        preview.Click+=async delegate{await Preview();};
        save.Click+=async delegate{if(reviewToken==null)return;using(var d=new SaveFileDialog{Filter="Receipt (*.json)|*.json",FileName="slice.receipt.json",AddExtension=true})if(d.ShowDialog()==DialogResult.OK)await Save(d.FileName);};
        check.Click+=async delegate{using(var d=new OpenFileDialog{Filter="Receipt (*.json)|*.json|All files|*.*"})if(d.ShowDialog()==DialogResult.OK)await Check(d.FileName);};
        cancel.Click+=delegate{Stop();};FormClosing+=(o,e)=>{if(busy){e.Cancel=true;if(!publishing)Stop();else state.Text="Finishing atomic publication; wait for the result.";}};RefreshButtons();
    }
    static string Safe(string text,bool multiline){
        var b=new StringBuilder();foreach(char c in text){
            if(c=='\n'&&multiline){b.Append("\\n\r\n");continue;}
            if(c=='\r'&&multiline){b.Append("\\r");continue;}
            if(char.IsControl(c)||(c>=0x2028&&c<=0x202e)||(c>=0x2066&&c<=0x2069)||c==0x061c||c==0x200e||c==0x200f||c==0xfeff)b.AppendFormat("\\u{0:x4}",(int)c);else b.Append(c);
        }return b.ToString();
    }
    void InvalidateReview(){reviewToken=null;include.Checked=false;reviewed.Text="Selection not yet reviewed. Use Preview & hash.";RefreshButtons();}
    void ResetPage(){pagesCache.Clear();cacheOrder.Clear();sourceStamp=null;skip=total=0;hasMore=false;rows.Clear();grid.RowCount=0;pageLabel.Text="New search";sourceLabel.Text=path.Text.Length==0?"No source selected":"Source selected";InvalidateReview();RefreshButtons();}
    void RefreshButtons(){
        bool selected=path.Text.Length>0;
        browse.Enabled=!busy;find.Enabled=!busy&&selected&&query.Text.Length>0;previous.Enabled=!busy&&sourceStamp!=null&&skip>0;
        next.Enabled=!busy&&sourceStamp!=null&&hasMore;preview.Enabled=!busy&&selected&&selection.Text.Trim().Length>0;
        save.Enabled=!busy&&reviewToken!=null;include.Enabled=save.Enabled;check.Enabled=!busy&&selected;
        chooseRows.Enabled=!busy&&rows.Count>0;grid.Enabled=!busy;query.Enabled=regex.Enabled=ignoreCase.Enabled=selection.Enabled=!busy;
        cancel.Enabled=busy&&!publishing;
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
            state.Text=String.Format("{0:N0} / {1:N0} bytes read; results provisional until complete",bytes,size);
        }
    }
    async Task<Dictionary<string,object>> Child(string input,Action<Dictionary<string,object>> onEvent,params string[] args){
        if(busy)throw new InvalidOperationException("Another operation is running.");
        busy=true;cancelled=false;publishing=false;progress.Value=0;state.Text="Opening stable source…";RefreshButtons();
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
                    else if(kind=="publishing"){publishing=true;state.Text="Publishing complete receipt (no overwrite)…";RefreshButtons();}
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
    async Task Search(long offset,bool reset){
        if(reset){pagesCache.Clear();cacheOrder.Clear();sourceStamp=null;skip=total=0;hasMore=false;}InvalidateReview();rows.Clear();grid.RowCount=0;pageLabel.Text="Scanning…";
        try{
            string expected=sourceStamp,newStamp=null;long selected=0;
            Page cached;
            if(!reset&&expected!=null&&pagesCache.TryGetValue(offset,out cached)){
                var info=await Child(null,null,"source-info",path.Text,"--events");
                if((string)info["source_stamp"]!=expected)throw new InvalidOperationException("Source changed; start a new search.");
                rows.AddRange(cached.Rows);grid.RowCount=rows.Count;skip=offset;total=cached.Total;hasMore=cached.More;pageLabel.Text=cached.Label;sourceLabel.Text=cached.SourceLabel;
                state.Text="Cached page; source metadata unchanged. Exact preview independently hashes whole source.";
                return;
            }
            var argv=new List<string>{"scan-stdin",path.Text,"--skip",offset.ToString(CultureInfo.InvariantCulture),"--take",PageSize.ToString(CultureInfo.InvariantCulture),"--context","1"};
            if(regex.Checked)argv.Add("--regex");if(ignoreCase.Checked)argv.Add("--ignore-case");
            var r=await Child(query.Text,e=>{
                if((string)e["event"]=="begin"){
                    newStamp=(string)e["source_stamp"];if(expected!=null&&expected!=newStamp)throw new InvalidOperationException("Source changed; start a new search.");
                    sourceLabel.Text=String.Format("{0}  •  {1:N0} bytes",(string)e["encoding"],N(e,"source_bytes"));
                }else if((string)e["event"]=="row"){
                    if(rows.Count>=PageSize*3)throw new InvalidOperationException("Result page exceeded bound");
                    var item=(Dictionary<string,object>)e["row"];rows.Add(item);if(Convert.ToBoolean(item["page_hit"]))selected++;
                    grid.RowCount=rows.Count;pageLabel.Text="Provisional • "+selected+" hits";
                }
            },argv.ToArray());
            if(!Convert.ToBoolean(r["scan_complete"])||newStamp==null||(string)r["source_stamp"]!=newStamp)throw new InvalidOperationException("Incomplete scan");
            sourceStamp=newStamp;skip=N(r,"skip");total=N(r,"total_hits");hasMore=Convert.ToBoolean(r["has_more"]);
            pageLabel.Text=selected==0?"0 page hits / "+total: String.Format("Hits {0:N0}–{1:N0} of {2:N0}",skip+1,skip+selected,total);
            state.Text="Complete scan. Double-click or select rows, then preview exact evidence.";
            if(!pagesCache.ContainsKey(skip)){
                if(pagesCache.Count>=6)pagesCache.Remove(cacheOrder.Dequeue());
                cacheOrder.Enqueue(skip);
                pagesCache.Add(skip,new Page{Rows=new List<Dictionary<string,object>>(rows),Total=total,More=hasMore,Label=pageLabel.Text,SourceLabel=sourceLabel.Text});
            }
        }catch(Exception e){pagesCache.Clear();cacheOrder.Clear();sourceStamp=null;hasMore=false;rows.Clear();grid.RowCount=0;pageLabel.Text="Incomplete";state.Text=cancelled?"Cancelled; no complete result.":Safe(e.Message,false);}
        finally{RefreshButtons();}
    }
    async Task Preview(){
        InvalidateReview();
        try{
            var r=await Child(null,null,"preview-ranges",path.Text,selection.Text,"--events");
            if(sourceStamp!=null&&(string)r["source_stamp"]!=sourceStamp)throw new InvalidOperationException("Source changed since search; start a new search.");
            var sb=new StringBuilder();
            sb.AppendLine(String.Format("{0} | {1:N0} selected raw bytes",r["encoding"],r["selected_bytes"]));
            sb.AppendLine("Whole source SHA-256: "+r["source_sha256"]);sb.AppendLine("Control characters and line endings are shown as escapes.");
            foreach(var obj in (System.Collections.IEnumerable)r["ranges"]){
                var x=(Dictionary<string,object>)obj;var sel=(Dictionary<string,object>)x["selection"];var exact=(Dictionary<string,object>)x["exact"];
                sb.AppendLine(String.Format("\r\nLines {0}–{1} | bytes [{2}, {3})",sel["first_line"],sel["last_line"],x["byte_start"],x["byte_end"]));
                sb.AppendLine(Safe((string)exact["decoded_text"],true));
            }
            reviewed.Text=sb.ToString();reviewToken=(string)r["preview_token"];state.Text="Whole source and exact selection reviewed. Receipt omits text by default.";
        }catch(Exception e){state.Text=Safe(e.Message,false);}
        finally{RefreshButtons();}
    }
    async Task Save(string file){
        try{
            var a=new List<string>{"seal",path.Text,selection.Text,reviewToken,file,"--events"};if(include.Checked)a.Add("--include-text");
            var r=await Child(null,null,a.ToArray());state.Text=Convert.ToBoolean(r["text_included"])?"Receipt saved with exact bytes/text; review before sharing.":"Receipt saved without path, query or text.";
        }catch(Exception e){state.Text=Safe(e.Message,false);}
        finally{RefreshButtons();}
    }
    async Task Check(string file){
        try{var r=await Child(null,null,"check",path.Text,file,"--events");if(!(bool)r["verified"])throw new InvalidOperationException("Source not verified");state.Text="Verified: whole source, exact ranges and included bytes match. Not proof of origin.";}
        catch(Exception e){state.Text=Safe(e.Message,false);}
        finally{RefreshButtons();}
    }
    public async Task Smoke(string folder){
        string input=Path.Combine(folder,"本機 smoke & test.log"), receipt=Path.Combine(folder,"receipt.json"), exact=Path.Combine(folder,"exact.json");
        if(File.Exists(input)||File.Exists(receipt)||File.Exists(exact))throw new IOException("Use empty smoke directory.");
        string data=String.Join("\r\n",Enumerable.Range(1,56).Select(i=>i+" smoke \"NEEDLE\"").ToArray());
        File.WriteAllText(input,data,new UnicodeEncoding(false,true,true));path.Text=input;query.Text="needle";ignoreCase.Checked=true;
        await Search(0,true);if(total!=56||!hasMore||rows.Count!=51)throw new Exception("first page: "+state.Text);
        await Search(50,false);if(total!=56||hasMore||rows.Count!=7||skip!=50)throw new Exception("second page: "+state.Text);
        var sw=Stopwatch.StartNew();
        await Search(0,false);sw.Stop();double prevMs=sw.Elapsed.TotalMilliseconds;if(!state.Text.StartsWith("Cached page")||rows.Count!=51)throw new Exception("cached page: "+state.Text);
        sw.Restart();await Search(50,false);sw.Stop();double nextMs=sw.Elapsed.TotalMilliseconds;if(!state.Text.StartsWith("Cached page")||rows.Count!=7)throw new Exception("cached next: "+state.Text);
        selection.Text="51-52,55";await Preview();if(reviewToken==null||!save.Enabled||!reviewed.Text.Contains("55 smoke"))throw new Exception("preview: "+state.Text);
        await Save(receipt);if(!File.Exists(receipt)||File.ReadAllText(receipt).Contains("NEEDLE"))throw new Exception("digest save: "+state.Text);
        await Check(receipt);if(!state.Text.StartsWith("Verified:"))throw new Exception("verify: "+state.Text);
        include.Checked=true;await Save(exact);if(!File.Exists(exact)||!File.ReadAllText(exact).Contains("NEEDLE"))throw new Exception("exact save failed");
        File.WriteAllText(input,data.Replace("1 smoke","0 smoke"),new UnicodeEncoding(false,true,true));
        string stale=Path.Combine(folder,"stale.json");await Save(stale);if(File.Exists(stale))throw new Exception("stale review accepted");
        selection.Text="52";if(save.Enabled)throw new Exception("stale UI approval");
        // Real GUI cancellation, using only an owned synthetic file. Stop the
        // actual child, clear provisional rows and ensure no completion label.
        string cancelledFile=Path.Combine(folder,"cancel-fixture.log");
        try{
            byte[] block=Encoding.ASCII.GetBytes(String.Concat(Enumerable.Repeat("HIT "+new string('z',1019)+"\n",1024).ToArray()));
            using(var f=new FileStream(cancelledFile,FileMode.CreateNew,FileAccess.Write))for(int i=0;i<128;i++)f.Write(block,0,block.Length);
            path.Text=cancelledFile;query.Text="HIT";var running=Search(0,true);
            if(!busy)throw new Exception("child did not start");
            await Task.Delay(1);if(!busy)throw new Exception("scan completed before cancellation test");
            sw.Restart();Stop();await running;sw.Stop();
            if(!state.Text.Contains("Cancelled")||grid.Rows.Count!=0||sourceStamp!=null)throw new Exception("GUI cancellation: "+state.Text);
            double cancelledMs=sw.Elapsed.TotalMilliseconds;
            long parent=Process.GetCurrentProcess().PeakWorkingSet64;
            if(measuredChildren<8||maxChildPeak==0)throw new Exception("child memory measure unavailable");
            File.WriteAllText(Path.Combine(folder,"metrics.json"),json.Serialize(new{cached_previous_ms=prevMs,cached_next_ms=nextMs,cancel_ms=cancelledMs,parent_peak_working_set_bytes=parent,maximum_measured_child_peak_working_set_bytes=maxChildPeak,measured_children=measuredChildren,combined_individual_peaks_upper_bound_bytes=parent+maxChildPeak}));
        }finally{if(File.Exists(cancelledFile))File.Delete(cancelledFile);}

    }
    public async Task CaptureDemo(string folder){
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
            using(var image=new Bitmap(Width,Height)){
                DrawToBitmap(image,new Rectangle(0,0,Width,Height));image.Save(Path.Combine(folder,"demo.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }finally{Hide();}

    }
    [STAThread] public static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var w=new Desk()){
            if(args.Length==2&&(args[0]=="--smoke"||args[0]=="--capture-demo")){
                try{w.captureOnly=args[0]=="--capture-demo";var t=args[0]=="--smoke"?w.Smoke(args[1]):w.CaptureDemo(args[1]);while(!t.IsCompleted){Application.DoEvents();System.Threading.Thread.Sleep(5);}t.GetAwaiter().GetResult();return 0;}
                catch(Exception ex){Console.Error.WriteLine(ex);return 2;}
            }
            if(args.Length!=0)return 2;Application.Run(w);return 0;
        }
    }
}
