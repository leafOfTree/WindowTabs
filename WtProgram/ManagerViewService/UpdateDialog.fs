namespace Bemo

open System
open System.Drawing
open System.IO
open System.Net.Http
open System.Runtime.InteropServices
open System.Windows.Forms
open Bemo.Json

module UpdateDialog =
    [<DllImport("user32.dll")>]
    extern bool private HideCaret(IntPtr hwnd)

    type private DownloadTrack() as this =
        inherit Panel()
        do this.DoubleBuffered <- true

    type private ReleaseNotesBox() =
        inherit RichTextBox()
        override this.WndProc(message) =
            if message.Msg=WindowMessages.WM_SETCURSOR && (message.LParam.ToInt64() &&& 0xffffL)=1L then
                Cursor.Current <- this.Cursor
                message.Result <- IntPtr(1)
            else
                base.WndProc(&message)
                // RichEdit can restore the caret when a click ends, even in read-only mode.
                if message.Msg=0x0007 && this.Focused then HideCaret(this.Handle) |> ignore
                elif message.Msg=WindowMessages.WM_LBUTTONUP && this.Focused then
                    let gui = Win32Helper.GetGUIThreadInfo(WinBaseApi.GetCurrentThreadId())
                    if gui.flags &&& 1<>0 then HideCaret(this.Handle) |> ignore

    let private releasesPage = "https://github.com/leafOfTree/WindowTabs/releases"
    type Release = { tag:string; notes:string; version:Version; digest:string option }

    let private versionPattern = Text.RegularExpressions.Regex(@"\A(\d+\.\d+\.\d+)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z")

    let private versionKey (text:string) =
        let parts = versionPattern.Match(text)
        match Version.TryParse(parts.Groups.[1].Value) with
        | false,_ -> None
        | true,number ->
            // Numeric identifiers sort before words and beta.10 follows beta.2.
            let suffix = parts.Groups.[2]
            let identifiers =
                suffix.Value.Split('.')
                |> Array.map(fun part ->
                    if part<>"" && Seq.forall Char.IsDigit part then
                        let digits = part.TrimStart('0')
                        false,digits.Length,digits
                    else true,0,part)
                |> Array.toList
            Some(number,not suffix.Success,identifiers)

    let validVersion text = (versionKey text).IsSome

    let private assetDigest (json:JObject) =
        json.getObjectArray("assets") |> Option.bind(fun assets ->
            assets.toArray |> Array.tryFind(fun asset -> asset.getString("name") = Some "WindowTabs.exe")
            |> Option.bind(fun asset -> asset.getString("digest"))
            |> Option.filter(fun value -> value <> null && Text.RegularExpressions.Regex.IsMatch(value, @"\Asha256:[a-fA-F0-9]{64}\z"))
            |> Option.map(fun value -> value.Substring(7)))

    let private tryRelease includePreview (json:JObject) =
        let tag = json.getString("tag_name") |> Option.defaultValue ""
        let version = if String.IsNullOrEmpty tag || tag.[0]<>'v' then None else versionKey (tag.Substring(1))
        match version with
        | Some(number,stable,_) when (stable || includePreview) && json.getBool("draft")=Some false &&
                                     json.getBool("prerelease")=Some(not stable) ->
            Some { digest=assetDigest json; tag=tag; notes=json.getString("body") |> Option.defaultValue ""; version=number }
        | _ -> None

    let parseRelease text =
        tryRelease false (JObject.Parse(text))
        |> Option.defaultWith(fun () -> invalidArg "text" "Expected a published stable release.")

    let private releaseKey (r:Release) = versionKey (r.tag.Substring(1))

    let parseUpdates includePreview text =
        if not includePreview then parseRelease text
        else
            (JToken.Parse(text) :?> JArray).Children()
            |> Seq.choose(fun item -> tryRelease true (item :?> JObject))
            |> Seq.maxBy releaseKey

    /// Keep the cached release language-neutral so changing the UI language needs no download.
    let notesForLanguage language (body:string) =
        let marker = "<!-- windowtabs:notes "
        let rec read (offset:int) english =
            let start = body.IndexOf(marker,offset,StringComparison.Ordinal)
            if start<0 then english
            else
                let first = start+marker.Length
                let finish = body.IndexOf("-->",first,StringComparison.Ordinal)
                if finish<0 then english
                else
                    let block = body.Substring(first,finish-first).Split([|'\n'|],2)
                    let code = block.[0].Trim()
                    let text = if block.Length=2 then block.[1].Trim() else ""
                    if text<>"" && code=language then Some text
                    else read (finish+3) (if text<>"" && code="en" then Some text else english)
        let first = body.IndexOf(marker,StringComparison.Ordinal)
        if first<0 then body
        else
            match read first None with
            | Some text -> text
            | None -> body.Substring(0,first).TrimEnd()

    let isNewer (current:string) release =
        match versionKey current,releaseKey release with
        | Some installed,Some offered -> offered>installed
        | _ -> false

    let downloadVerifiedFrom (url:string) hash (cancel:Threading.CancellationToken) report = async {
        use client = new HttpClient(Timeout=TimeSpan.FromMinutes(2.),MaxResponseContentBufferSize=64L*1024L*1024L)
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WindowTabs")
        use timeout = Threading.CancellationTokenSource.CreateLinkedTokenSource(cancel)
        timeout.CancelAfter(TimeSpan.FromMinutes(2.))
        let token = timeout.Token
        try
            let! response = client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token) |> Async.AwaitTask
            use response = response
            response.EnsureSuccessStatusCode() |> ignore
            let length = response.Content.Headers.ContentLength.GetValueOrDefault()
            let limit = 64L*1024L*1024L
            if length > limit then raise (InvalidDataException())
            use! source = response.Content.ReadAsStreamAsync() |> Async.AwaitTask
            use abort = token.Register(fun () -> try source.Dispose() with _ -> ())
            token.ThrowIfCancellationRequested()
            use output = new MemoryStream()
            let buffer = Array.zeroCreate<byte> (64*1024)
            let clock = Diagnostics.Stopwatch.StartNew()
            report 0L length
            let mutable reading = true
            while reading do
                let! count = source.ReadAsync(buffer,0,buffer.Length,token) |> Async.AwaitTask
                if count=0 then reading <- false
                else
                    if output.Length + int64 count > limit then raise (InvalidDataException())
                    output.Write(buffer,0,count)
                    if clock.ElapsedMilliseconds >= 80L then
                        report output.Length length
                        clock.Restart()
            token.ThrowIfCancellationRequested()
            if length>0L && output.Length<>length then raise (EndOfStreamException())
            report output.Length output.Length
            let bytes = output.ToArray()
            use sha = Security.Cryptography.SHA256.Create()
            let actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","")
            if not (String.Equals(actual,hash,StringComparison.OrdinalIgnoreCase)) then raise (InvalidDataException())
            token.ThrowIfCancellationRequested()
            return bytes
        with _ when cancel.IsCancellationRequested ->
            return raise (OperationCanceledException(cancel))
    }

    let private downloadVerified r hash cancel report =
        downloadVerifiedFrom (releasesPage+"/download/"+r.tag+"/WindowTabs.exe") hash cancel report

    [<DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)>]
    extern Microsoft.Win32.SafeHandles.SafeFileHandle private CreateFileW(string path, uint32 access, uint32 share, IntPtr security, uint32 disposition, uint32 flags, IntPtr templateFile)

    let private markInternetFile path =
        use handle = CreateFileW(path+":Zone.Identifier",0x40000000u,0u,IntPtr.Zero,2u,0u,IntPtr.Zero)
        if handle.IsInvalid then raise (ComponentModel.Win32Exception(Marshal.GetLastWin32Error()))
        use stream = new FileStream(handle,FileAccess.Write)
        use writer = new StreamWriter(stream)
        writer.Write("[ZoneTransfer]\r\nZoneId=3\r\n")

    let private saveWithProgress download r hash (destination:string) (cancel:Threading.CancellationToken) tryCommit report = async {
        let! bytes = download r hash cancel report
        cancel.ThrowIfCancellationRequested()
        let stage = Path.Combine(Path.GetDirectoryName(destination),Guid.NewGuid().ToString("N")+".tmp")
        try
            File.WriteAllBytes(stage,bytes)
            markInternetFile stage
            if not (tryCommit()) then raise (OperationCanceledException(cancel))
            if File.Exists(destination) then File.Replace(stage,destination,null)
            else File.Move(stage,destination)
        finally File.Delete(stage)
    }

    let private prepareUpdate download r hash errorText (cancel:Threading.CancellationToken) tryCommit report = async {
        let exe = Application.ExecutablePath
        let stage = Path.Combine(Path.GetDirectoryName(exe), ".WindowTabs-"+Guid.NewGuid().ToString("N")+".exe")
        let mutable handedOff = false
        try
            let! bytes = download r hash cancel report
            cancel.ThrowIfCancellationRequested()
            File.WriteAllBytes(stage,bytes)
            use stream = typeof<Release>.Assembly.GetManifestResourceStream("ApplyUpdate.ps1")
            use reader = new StreamReader(stream)
            let command = reader.ReadToEnd()
            let shell = Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")
            let info = Diagnostics.ProcessStartInfo(shell, "-NoProfile -NonInteractive -Command \""+command+"\"",
                                                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true)
            use parent = Diagnostics.Process.GetCurrentProcess()
            for key,value in ["TARGET",exe;"STAGE",stage;"HASH",hash;"VERSION",r.tag.Substring(1);"PID",string parent.Id;"ERROR",errorText] do
                info.EnvironmentVariables.["WINDOWTABS_UPDATE_"+key] <- value
            if not (tryCommit()) then raise (OperationCanceledException(cancel))
            use helper = Diagnostics.Process.Start(info)
            if helper.StandardOutput.ReadLine() <> "ready" then raise (InvalidDataException())
            handedOff <- true
        finally
            if not handedOff then File.Delete(stage)
    }

    let changed = Event<unit>()
    let mutable private release : Release option = None
    let mutable private busy = false
    let mutable private failed = false
    let mutable private nextCheck = DateTime.MinValue
    let private newer() = release |> Option.filter(isNewer AssemblyInfo.informationalVersion)
    let private skipped r = r.tag = (Services.settings.getValue("ignoredReleaseTag") :?> string)
    let available() = newer() |> Option.exists (skipped >> not)
    let private includePreviews() = unbox<bool>(Services.settings.getValue("prereleaseUpdates"))
    let private cachePath preview = Services.settings.path + (if preview then ".prerelease-cache" else ".release-cache")

    let private check() =
        if not busy then
            let preview = includePreviews()
            let path = cachePath preview
            let invoker = InvokerService.invoker
            busy <- true
            failed <- false
            changed.Trigger()
            async {
                let! result = Async.Catch(async {
                    use client = new HttpClient(Timeout=TimeSpan.FromSeconds(15.),MaxResponseContentBufferSize=16L*1024L*1024L)
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("WindowTabs")
                    let endpoint = if preview then "?per_page=30" else "/latest"
                    let! body = client.GetStringAsync("https://api.github.com/repos/leafOfTree/WindowTabs/releases"+endpoint) |> Async.AwaitTask
                    let found = parseUpdates preview body
                    try File.WriteAllText(path,body) with :? IOException | :? UnauthorizedAccessException -> ()
                    return found })
                invoker.asyncInvoke(fun () ->
                    busy <- false
                    match result with
                    | _ when preview<>includePreviews() -> ()
                    | Choice1Of2 found ->
                        release <- Some found
                        nextCheck <- DateTime.UtcNow.AddDays(1.)
                    | Choice2Of2 _ ->
                        failed <- true
                        nextCheck <- DateTime.UtcNow.AddHours(1.)
                    changed.Trigger())
            } |> Async.Start

    let private loadChannel() =
        let preview = includePreviews()
        release <- None
        failed <- false
        nextCheck <- DateTime.MinValue
        try
            let path = cachePath preview
            release <- Some(parseUpdates preview (File.ReadAllText(path)))
            nextCheck <- (min DateTime.UtcNow (File.GetLastWriteTimeUtc(path))).AddDays(1.)
        with _ -> ()
        changed.Trigger()

    let private startChecks (refreshTray:unit -> unit) =
        loadChannel()
        let channel = Services.settings.notifyValue "prereleaseUpdates" (fun _ -> loadChannel())
        let subscription = changed.Publish.Subscribe(refreshTray)
        let timer = new Timer(Interval=30000)
        timer.Tick.Add(fun _ ->
            timer.Interval <- 15*60*1000
            if DateTime.UtcNow >= nextCheck && unbox<bool>(Services.settings.getValue("automaticUpdates")) then check())
        timer.Start()
        { new IDisposable with member _.Dispose() = timer.Dispose(); subscription.Dispose(); channel.Dispose() }

    let start refreshTray =
        if SettingsCatalog.packaged then { new IDisposable with member _.Dispose() = () }
        else startChecks refreshTray

    /// Release notes arrive as Markdown with either Unix or Windows line endings.
    let formatNotes (body:string) =
        body.Replace("\r\n","\n").Replace('\r','\n').Split('\n')
        |> Array.map(fun line ->
            let heading = line.TrimStart('#')
            if heading.Length<line.Length && heading.StartsWith(" ") then heading.TrimStart(),true
            elif line.StartsWith("- ") || line.StartsWith("* ") then "• "+line.Substring(2),false
            elif line.Trim()="<details>" || line.Trim()="</details>" then "",false
            elif line.StartsWith("<summary>") && line.EndsWith("</summary>") then line.Substring(9,line.Length-19),true
            else line,false)

    type NoteStyle = Heading | Bold | Link of Uri | Disclosure of int
    let private referencePath = Text.RegularExpressions.Regex(@"^/leafOfTree/WindowTabs/(?:pull|issues)/([0-9]+)/?$",
                                                             Text.RegularExpressions.RegexOptions.IgnoreCase ||| Text.RegularExpressions.RegexOptions.CultureInvariant)
    let private linkLabel (uri:Uri) url label =
        if label=url && uri.Host="github.com" && uri.IsDefaultPort && uri.UserInfo="" then
            let reference = referencePath.Match(uri.AbsolutePath)
            if reference.Success then "#"+reference.Groups.[1].Value else label
        else label
    let private inlineMarkup =
        Text.RegularExpressions.Regex(@"\*\*([^*\n]+)\*\*|\[([^\]\n]+)\]\((https?://[^\s()<>]+)\)|(https?://[^\s<>]+)",
                                      Text.RegularExpressions.RegexOptions.IgnoreCase)

    let styledNotes body =
        let text = Text.StringBuilder()
        let spans = ResizeArray<int * int * NoteStyle>()
        let add style (value:string) =
            spans.Add(text.Length,value.Length,style)
            text.Append(value) |> ignore
        for index,(line,heading) in formatNotes body |> Array.indexed do
            if index>0 then text.Append('\n') |> ignore
            let start = text.Length
            let firstSpan = spans.Count
            let mutable offset = 0
            for m in inlineMarkup.Matches(line) |> Seq.cast<Text.RegularExpressions.Match> do
                text.Append(line,offset,m.Index-offset) |> ignore
                offset <- m.Index+m.Length
                if m.Groups.[1].Success then add Bold m.Groups.[1].Value
                else
                    let named = m.Groups.[2].Success
                    let url = if named then m.Groups.[3].Value else m.Value.TrimEnd('.',',',';',':','!',')',']')
                    match Uri.TryCreate(url,UriKind.Absolute) with
                    | true,uri when (uri.Scheme="https" || uri.Scheme="http") && uri.Host<>"" ->
                        add (Link uri) (linkLabel uri url (if named then m.Groups.[2].Value else url))
                        if not named then text.Append(m.Value.Substring(url.Length)) |> ignore
                    | _ -> text.Append(m.Value) |> ignore
            text.Append(line,offset,line.Length-offset) |> ignore
            if heading then spans.Insert(firstSpan,(start,text.Length-start,Heading))
        text.ToString(),spans.ToArray()

    // Only fold complete details/summary pairs; an unfinished block must not hide the rest of a release.
    let private detailTags =
        Text.RegularExpressions.Regex(@"<details(?<open>\s+open(?:\s*=\s*(?:""[^""]*""|'[^']*'|open))?)?\s*>\s*<summary\s*>(?<title>[^<]*)</summary\s*>|</details\s*>",
                                      Text.RegularExpressions.RegexOptions.IgnoreCase)

    let foldNotes toggled (body:string) =
        let tags = detailTags.Matches(body) |> Seq.cast<Text.RegularExpressions.Match> |> Seq.toArray
        if tags.Length=0 then styledNotes body
        else
            let ends = Array.create tags.Length -1
            let pending = Collections.Generic.Stack<int>()
            for i,tag in Array.indexed tags do
                if tag.Groups.["title"].Success then pending.Push(i)
                elif pending.Count>0 then ends.[pending.Pop()] <- i
            let text = Text.StringBuilder()
            let spans = ResizeArray<int * int * NoteStyle>()
            let appendChunk (chunk:string) =
                if chunk<>"" then
                    let rendered,runs = styledNotes chunk
                    let offset = text.Length
                    text.Append(rendered) |> ignore
                    for start,length,style in runs do spans.Add(offset+start,length,style)
            let mutable offset,i = 0,0
            while i<tags.Length do
                let tag = tags.[i]
                appendChunk (body.Substring(offset,tag.Index-offset))
                if ends.[i]>=0 then
                    let expanded = tag.Groups.["open"].Success <> Set.contains i toggled
                    if text.Length>0 && text.[text.Length-1]<>'\n' then text.Append('\n') |> ignore
                    let start = text.Length
                    text.Append(if expanded then "▼ " else "▶ ") |> ignore
                    appendChunk (tag.Groups.["title"].Value.Trim())
                    spans.Add(start,text.Length-start,Disclosure i)
                    if not expanded then i <- ends.[i]
                    let next = tags.[i].Index+tags.[i].Length
                    if next<body.Length && body.[next]<>'\n' && body.[next]<>'\r' then text.Append('\n') |> ignore
                elif tag.Groups.["title"].Success then appendChunk tag.Groups.["title"].Value
                offset <- tags.[i].Index+tags.[i].Length
                i <- i+1
            appendChunk (body.Substring(offset))
            text.ToString(),spans.ToArray()

    let private showNotes (notes:RichTextBox) toggled body =
        let text,spans = foldNotes toggled body
        notes.Text <- text
        notes.SelectAll()
        notes.SelectionFont <- SettingsUi.bodyFont()
        notes.SelectionColor <- (SettingsColors.current()).text
        for start,length,style in spans do
            notes.Select(start,length)
            match style with
            | Heading | Disclosure _ -> notes.SelectionFont <- SettingsUi.font (SettingsUi.uiFamily()) 11.5f FontStyle.Bold
            | Bold -> notes.SelectionFont <- SettingsUi.font (SettingsUi.uiFamily()) 10.5f FontStyle.Bold
            | Link _ ->
                notes.SelectionColor <- (SettingsColors.current()).accentText
        notes.Select(0,0)
        spans

    /// Clip the native track outside the reading area. RichEdit still owns wheel,
    /// keyboard and selection scrolling, so the thumb follows its actual scroll range.
    let private notesFrame (notes:RichTextBox) isFormatting =
        let frame = new Panel(Dock=DockStyle.Fill)
        let clip = new Panel(Dock=DockStyle.Fill)
        let bar = new SettingsScrollBar(Dock=DockStyle.Right,Visible=false)
        let mutable contentHeight = 0
        let sync() =
            if notes.IsHandleCreated && not (isFormatting()) then
                let mutable info = SCROLLINFO(cbSize=Marshal.SizeOf<SCROLLINFO>(),fMask=7)
                if WinUserApi.GetScrollInfo(notes.Handle,1,&info) then
                    let maximum = if contentHeight<=notes.ClientSize.Height then 0 else info.nMax-info.nMin+1-info.nPage
                    bar.configure(maximum,info.nPage,info.nPos)
        let arrange() =
            let nativeWidth = notes.Width-notes.ClientSize.Width
            notes.SetBounds(0,0,clip.ClientSize.Width+nativeWidth,clip.ClientSize.Height)
            sync()
        clip.Controls.Add(notes)
        frame.Controls.Add(clip)
        frame.Controls.Add(bar)
        clip.SizeChanged.Add(fun _ -> arrange())
        notes.HandleCreated.Add(fun _ -> arrange())
        notes.ContentsResized.Add(fun e ->
            contentHeight <- e.NewRectangle.Height
            sync())
        notes.VScroll.Add(fun _ -> sync())
        let scrollTo value =
            let mutable point = POINT(0,value)
            WinUserApi.SendMessage(notes.Handle,0x04DE,0,&point) |> ignore // EM_SETSCROLLPOS
            sync()
        bar.changed.Add(scrollTo)
        bar.MouseWheel.Add(fun e ->
            let mutable point = POINT()
            WinUserApi.SendMessage(notes.Handle,0x04DD,0,&point) |> ignore // EM_GETSCROLLPOS
            scrollTo (max 0 (point.Y+SmoothScroller.wheelStep e.Delta notes.Height)))
        frame,sync

    type private Indicator = Checking | Latest | Failed | Hidden

    let private statusIndicator (host:Panel) =
        let size = Dpi.scale 64
        let icon = new PictureBox(Size=Size(size,size),Visible=false,TabStop=false)
        host.Controls.Add(icon)
        let center() = icon.Location <- Point((host.Width-size)/2,(host.Height-size)/2)
        host.Resize.Add(fun _ -> center())
        center()
        let mutable state = Hidden
        let clock = Diagnostics.Stopwatch()
        let timer = new Timer(Interval=16)
        icon.Disposed.Add(fun _ -> timer.Dispose())
        timer.Tick.Add(fun _ ->
            if state=Latest && clock.ElapsedMilliseconds>=240L then timer.Stop()
            icon.Invalidate())
        icon.Paint.Add(fun e ->
            let p = SettingsColors.current()
            let g = e.Graphics
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            let scale = float32 size / 64.f
            g.ScaleTransform(scale,scale)
            let ms = float32 clock.ElapsedMilliseconds
            let color = match state with Latest -> p.success | Failed -> p.warning | _ -> p.accent
            use pen = new Pen(color,4.f,StartCap=Drawing2D.LineCap.Round,EndCap=Drawing2D.LineCap.Round,LineJoin=Drawing2D.LineJoin.Round)
            match state with
            | Checking ->
                use track = new Pen(Color.FromArgb(40,color),4.f)
                g.DrawEllipse(track,4,4,56,56)
                let sweep = 145.f - 90.f * cos (ms * 0.005f)
                g.DrawArc(pen,4.f,4.f,56.f,56.f,ms*0.4f-sweep/2.f,sweep)
            | Latest ->
                g.DrawEllipse(pen,4,4,56,56)
                let t = if timer.Enabled then min 1.f (ms/240.f) else 1.f
                let fraction = 1.f - (1.f-t)*(1.f-t)
                if fraction>0.f then
                    g.DrawLine(pen,18.f,32.f,18.f+10.f*min 1.f (fraction*3.f),32.f+10.f*min 1.f (fraction*3.f))
                if fraction>1.f/3.f then
                    let length = (fraction*3.f-1.f)*9.f
                    g.DrawLine(pen,28.f,42.f,28.f+length,42.f-length)
            | Failed ->
                g.DrawEllipse(pen,4,4,56,56)
                g.DrawLine(pen,32,18,32,35)
                use dot = new SolidBrush(color)
                g.FillEllipse(dot,29,42,6,6)
            | Hidden -> ())
        fun next ->
            if next<>state then
                state <- next
                clock.Restart()
                timer.Enabled <- SystemInformation.UIEffectsEnabled && (next=Checking || next=Latest)
                icon.Visible <- next<>Hidden
                icon.Invalidate()

    let showWith (owner:Form) fetch =
        let px = Dpi.scale
        use icon = Services.openIcon(ThemeService.appIconName)
        let screen = if isNull owner then Screen.FromPoint(Cursor.Position) else Screen.FromControl(owner)
        let availableSize = screen.WorkingArea.Size
        let fit w h = Size(min (px w) (availableSize.Width-px 32),min (px h) (availableSize.Height-px 64))
        use dialog = new Form(Text=tr Strings.Updates.title,Font=SettingsUi.bodyFont(),MinimizeBox=false,
                              Icon=icon,ShowInTaskbar=isNull owner,ClientSize=fit 744 490,
                              MinimumSize=fit 420 320,
                              StartPosition=(if isNull owner then FormStartPosition.CenterScreen else FormStartPosition.CenterParent))
        let table = new TableLayoutPanel(Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,
                                         Padding=Padding(px 26,px 22,px 26,px 18))
        table.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.f)) |> ignore
        for style in [RowStyle(SizeType.AutoSize);RowStyle(SizeType.Percent,100.f);RowStyle(SizeType.AutoSize)] do
            table.RowStyles.Add(style) |> ignore
        dialog.Controls.Add(table)
        let header = new TableLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                          Dock=DockStyle.Top,ColumnCount=2,RowCount=4,Margin=Padding.Empty)
        for _ in 1..4 do header.RowStyles.Add(RowStyle(SizeType.AutoSize)) |> ignore
        header.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.f)) |> ignore
        header.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        table.Controls.Add(header,0,0)
        let status = new Label(AutoSize=true,UseMnemonic=false,Margin=Padding.Empty,Anchor=AnchorStyles.Left,
                               Font=SettingsUi.font (SettingsUi.uiFamily()) 18.f FontStyle.Bold)
        header.Controls.Add(status,0,0)
        let versions = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding(0,px 6,0,0))
        let versionFont = SettingsUi.emphasizedFont 12.f
        let current = new Label(AutoSize=true,UseMnemonic=false,Margin=Padding.Empty,Tag="muted",Font=versionFont)
        let target = new SettingsLink("",WebLink,Name="release-version-link",Margin=Padding.Empty,Font=versionFont)
        let reminders = new SettingsIconButton(ReminderIcon,tr Strings.Updates.reminders,toggle=true,
                                                Name="version-reminders",Margin=Padding(px 4,0,0,0),Cursor=Cursors.Hand)
        current.Anchor <- AnchorStyles.Left
        target.Anchor <- AnchorStyles.Left
        versions.Controls.AddRange([|current;target;reminders|])
        header.Controls.Add(versions,0,1)
        let tools = new FlowLayoutPanel(Anchor=AnchorStyles.Left,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                        Margin=Padding.Empty,WrapContents=false)
        let updateToggle id =
            let setting = SettingsCatalog.find id
            let caption = new Label(Text=tr setting.text.caption,UseMnemonic=false,AutoSize=true,
                                    Anchor=AnchorStyles.Left,Margin=Padding(0,0,px 8,0))
            let toggle = SettingsBindings.settingToggle (SettingsCatalog.toggleKey setting.id)
            toggle.Name <- setting.id
            toggle.AccessibleName <- caption.Text
            toggle.AccessibleDescription <- tr setting.text.description + Environment.NewLine + releasesPage
            toggle.Anchor <- AnchorStyles.Left
            toggle.Margin <- Padding(0,0,px 12,0)
            caption.Click.Add(fun _ -> if toggle.Enabled then toggle.Checked <- not toggle.Checked)
            let help = SettingsHover(caption,toggle.AccessibleDescription)
            toggle.MouseEnter.Add(fun _ -> help.Hide())
            caption,toggle
        let caption,toggle = updateToggle "automatic-updates"
        let manual = SettingsUi.button (tr Strings.Updates.check)
        manual.Kind <- SettingsButtonKind.Subtle
        manual.Margin <- Padding.Empty
        tools.Controls.AddRange([|caption;toggle;manual|])
        header.Controls.Add(tools,1,0)
        let releases = new SettingsLink(tr Strings.Diagnostics.releases,WebLink,Name="all-releases-link",
                                       AccessibleDescription=releasesPage,Anchor=AnchorStyles.Right,Margin=Padding(0,px 6,0,0))
        header.Controls.Add(releases,1,1)
        let arrangeTools() =
            let room = dialog.ClientSize.Width-table.Padding.Horizontal
            let infoWidth = max (status.GetPreferredSize(Size.Empty).Width) (versions.GetPreferredSize(Size.Empty).Width)
            let linkWidth = releases.GetPreferredSize(Size.Empty).Width
            let settingsWidth = max (tools.GetPreferredSize(Size.Empty).Width) linkWidth
            let compact = infoWidth+settingsWidth+px 16 > room
            let stackLink = infoWidth+linkWidth+px 16 > room
            header.SuspendLayout()
            header.SetCellPosition(tools,if compact then TableLayoutPanelCellPosition(0,2) else TableLayoutPanelCellPosition(1,0))
            header.SetCellPosition(releases,if stackLink then TableLayoutPanelCellPosition(0,3) else TableLayoutPanelCellPosition(1,1))
            header.SetColumnSpan(releases,if stackLink then 2 else 1)
            header.SetColumnSpan(versions,if stackLink then 2 else 1)
            header.SetColumnSpan(tools,if compact then 2 else 1)
            header.SetColumnSpan(status,if compact then 2 else 1)
            tools.Anchor <- if compact then AnchorStyles.Left else AnchorStyles.Right
            tools.Margin <- if compact then Padding(0,px 8,0,0) else Padding.Empty
            header.ResumeLayout(true)
        dialog.ClientSizeChanged.Add(fun _ -> arrangeTools())
        let notes = new ReleaseNotesBox(ReadOnly=true,Cursor=Cursors.Arrow,BorderStyle=BorderStyle.None,
                                    DetectUrls=false,TabStop=true,ScrollBars=RichTextBoxScrollBars.ForcedVertical)
        let mutable formatting = false
        let readingArea,syncScroll = notesFrame notes (fun () -> formatting)
        /// RichEdit can paint and scroll synchronously for every range selected during formatting.
        let formatTogether action =
            let lockPaint = notes.IsHandleCreated && notes.Visible
            let redraw enabled =
                WinUserApi.SendMessage(notes.Handle,WindowMessages.WM_SETREDRAW,IntPtr(if enabled then 1 else 0),IntPtr.Zero) |> ignore
            formatting <- true
            try
                if lockPaint then redraw false
                action()
            finally
                if lockPaint then redraw true
                formatting <- false
                syncScroll()
                notes.Invalidate()
        let restyleInPlace action =
            let start,length = notes.SelectionStart,notes.SelectionLength
            let mutable scroll = POINT()
            WinUserApi.SendMessage(notes.Handle,0x04DD,0,&scroll) |> ignore
            formatTogether (fun () ->
                action()
                notes.Select(start,length)
                WinUserApi.SendMessage(notes.Handle,0x04DE,0,&scroll) |> ignore)
        let content = new Panel(Dock=DockStyle.Fill,Margin=Padding(0,px 20,0,px 16))
        table.Controls.Add(content,0,1)
        content.Controls.Add(readingArea)
        let showIndicator = statusIndicator content
        readingArea.Padding <- Padding(px 12)
        let download = SettingsUi.button (tr Strings.Updates.download)
        download.Kind <- SettingsButtonKind.Primary
        download.Anchor <- AnchorStyles.Right
        download.Margin <- Padding.Empty
        let saveOnly = SettingsUi.button (tr Strings.Updates.saveOnly)
        saveOnly.Anchor <- AnchorStyles.Right
        saveOnly.Margin <- Padding(0,0,px 8,0)
        let footer = new TableLayoutPanel(Dock=DockStyle.Fill,AutoSize=true,ColumnCount=4,Margin=Padding.Empty)
        let previewRow = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                             Anchor=AnchorStyles.Left,Margin=Padding.Empty,WrapContents=false)
        let previewCaption,previewToggle = updateToggle "prerelease-updates"
        previewToggle.KeepColorsWhenDisabled <- true
        previewRow.Controls.AddRange([|previewCaption;previewToggle|])
        footer.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        footer.Controls.Add(previewRow,0,0)
        footer.ColumnStyles.Add(ColumnStyle(SizeType.Percent,100.f)) |> ignore
        footer.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        let progress = new DownloadTrack(Name="download-progress",Anchor=(AnchorStyles.Left ||| AnchorStyles.Right),
                                 Height=px 5,Visible=false,AccessibleRole=AccessibleRole.ProgressBar,
                                 AccessibleName=tr Strings.Updates.downloading)
        let mutable targetFraction = -1.f
        let mutable startFraction = 0.f
        let mutable displayedFraction = 0.f
        let elapsed = Diagnostics.Stopwatch()
        use animation = new Timer(Interval=16)
        animation.Tick.Add(fun _ ->
            if targetFraction >= 0.f then
                let t = min 1.f (float32 elapsed.Elapsed.TotalMilliseconds / 90.f)
                displayedFraction <- startFraction + (targetFraction-startFraction)*t
                if t >= 1.f then animation.Stop()
            progress.Invalidate())
        progress.VisibleChanged.Add(fun _ ->
            if progress.Visible && targetFraction < 0.f then
                elapsed.Restart()
                animation.Start()
            else animation.Stop())
        progress.Paint.Add(fun e ->
            let palette = SettingsColors.current()
            let width,height = float32 progress.ClientSize.Width,float32 progress.ClientSize.Height
            let fill x w color =
                if w>0.f && height>0.f then
                    use path = SettingsShapes.rounded (RectangleF(x,0.f,w,height)) (min w height/2.f)
                    use brush = new SolidBrush(color)
                    e.Graphics.FillPath(brush,path)
            e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            fill 0.f width palette.border
            if targetFraction < 0.f then
                let segment = width/5.f
                let position = float32 ((1. - Math.Cos(elapsed.Elapsed.TotalSeconds*Math.PI))/2.)
                fill ((width-segment)*position) segment palette.accent
            else fill 0.f (width*displayedFraction) palette.accent)
        let actionArea = new Panel(Dock=DockStyle.Fill,Margin=Padding.Empty)
        actionArea.Controls.Add(progress)
        let alignProgress() =
            progress.SetBounds(0,(actionArea.ClientSize.Height-progress.Height)/2,max 0 (actionArea.ClientSize.Width-px 8),progress.Height)
        actionArea.SizeChanged.Add(fun _ -> alignProgress())
        footer.Controls.Add(actionArea,1,0)
        footer.ColumnStyles.Add(ColumnStyle(SizeType.AutoSize)) |> ignore
        footer.Controls.Add(saveOnly,2,0)
        let transfer = new Label(AutoSize=false,Visible=false,TextAlign=ContentAlignment.MiddleLeft,
                                 Anchor=AnchorStyles.Right,Margin=Padding(0,0,px 8,0),UseMnemonic=false)
        let cancel = SettingsUi.button (tr Strings.Common.cancel)
        cancel.Name <- "cancel-download"
        cancel.Anchor <- AnchorStyles.Right
        cancel.Margin <- Padding.Empty
        cancel.Visible <- false
        let primaryArea = new FlowLayoutPanel(AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                                              WrapContents=false,Anchor=AnchorStyles.Right,Margin=Padding.Empty)
        primaryArea.Controls.AddRange([|download :> Control; transfer :> Control; cancel :> Control|])
        footer.Controls.Add(primaryArea,3,0)
        table.Controls.Add(footer,0,2)
        let address = new Label(Name="link-destination",AutoSize=true,UseMnemonic=false,Visible=false,
                                Tag="surface",Padding=Padding(px 5,px 1,px 5,px 1))
        dialog.Controls.Add(address)
        address.BringToFront()
        let placeAddress() =
            address.MaximumSize <- Size(dialog.ClientSize.Width,0)
            address.Location <- Point(0,dialog.ClientSize.Height-address.Height)
        dialog.ClientSizeChanged.Add(fun _ -> placeAddress())
        use previewTimer = new Timer(Interval=300)
        let mutable pendingUrl = ""
        previewTimer.Tick.Add(fun _ ->
            previewTimer.Stop()
            if pendingUrl<>"" then
                address.Text <- pendingUrl
                placeAddress()
                address.Visible <- true)
        let preview url =
            previewTimer.Stop()
            address.Visible <- false
            pendingUrl <- url
            if url<>"" then previewTimer.Start()
        let releaseUrl r = releasesPage+"/tag/"+r.tag
        target.MouseEnter.Add(fun _ -> newer() |> Option.iter(releaseUrl >> preview))
        target.MouseLeave.Add(fun _ -> preview "")
        releases.MouseEnter.Add(fun _ -> preview releasesPage)
        releases.MouseLeave.Add(fun _ -> preview "")
        let mutable displayedNotes = ""
        let mutable links = [||]
        let mutable toggled = Set.empty
        let mutable disclosures = [||]
        let drawNotes() =
            let spans = showNotes notes toggled displayedNotes
            links <- spans |> Array.choose(function start,length,Link uri -> Some(start,length,uri) | _ -> None)
            disclosures <- spans |> Array.choose(function start,length,Disclosure id -> Some(start,length,id) | _ -> None)
        let disclosureAt index =
            disclosures |> Array.tryFind(fun (start,length,_) -> index>=start && index<=start+length)
        let disclosureAtPoint point =
            let index = notes.GetCharIndexFromPosition(point)
            let y = notes.GetPositionFromCharIndex(index).Y
            if point.Y>=y && point.Y<y+SettingsUi.sectionFont().Height then disclosureAt index else None
        let linkAt point =
            let caret = notes.GetCharIndexFromPosition(point)
            let nearest = notes.GetPositionFromCharIndex(caret)
            let index = if point.X<nearest.X && caret>0 then caret-1 else caret
            let first = notes.GetPositionFromCharIndex(index)
            let after = notes.GetPositionFromCharIndex(index+1)
            if point.X<first.X || (after.Y=first.Y && point.X>=after.X) ||
               point.Y<first.Y || point.Y>=first.Y+notes.Font.Height then None
            else links |> Array.tryFind(fun (start,length,_) -> index>=start && index<start+length)
        let mutable hovered = None
        let hover link =
            if link<>hovered then
                let old = hovered
                hovered <- link
                let underline style (offset,count,_) =
                    notes.Select(offset,count)
                    let font = notes.SelectionFont
                    if not (isNull font) then
                        let flags = if style then font.Style ||| FontStyle.Underline else font.Style &&& (~~~FontStyle.Underline)
                        use changedFont = new Font(font,flags)
                        notes.SelectionFont <- changedFont
                restyleInPlace (fun () ->
                    old |> Option.iter(underline false)
                    link |> Option.iter(underline true))
                notes.Cursor <- if link.IsSome then Cursors.Hand else Cursors.Arrow
                preview (link |> Option.map(fun (_,_,uri:Uri) -> uri.AbsoluteUri) |> Option.defaultValue "")
        let toggleSection (start,_,id) =
            hover None
            let mutable scroll = POINT()
            WinUserApi.SendMessage(notes.Handle,0x04DD,0,&scroll) |> ignore
            toggled <- if Set.contains id toggled then Set.remove id toggled else Set.add id toggled
            formatTogether (fun () ->
                drawNotes()
                notes.Select(start,0)
                WinUserApi.SendMessage(notes.Handle,0x04DE,0,&scroll) |> ignore)
        notes.MouseMove.Add(fun e ->
            let link = linkAt e.Location
            hover link
            notes.Cursor <- if link.IsSome || (disclosureAtPoint e.Location).IsSome then Cursors.Hand else Cursors.Arrow)
        notes.MouseLeave.Add(fun _ -> hover None)
        notes.VScroll.Add(fun _ ->
            let point = notes.PointToClient(Cursor.Position)
            if not formatting && notes.ClientRectangle.Contains(point) && not notes.IsDisposed then
                notes.BeginInvoke(Action(fun () ->
                    if not notes.IsDisposed && notes.ClientRectangle.Contains(notes.PointToClient(Cursor.Position)) then
                        hover (linkAt (notes.PointToClient(Cursor.Position))))) |> ignore)
        notes.MouseClick.Add(fun e ->
            if e.Button=MouseButtons.Left && notes.SelectionLength=0 then
                match linkAt e.Location with
                | Some(_,_,uri:Uri) ->
                    try Diagnostics.Process.Start(uri.AbsoluteUri) |> ignore with :? ComponentModel.Win32Exception -> ()
                | None -> disclosureAtPoint e.Location |> Option.iter toggleSection)
        notes.KeyDown.Add(fun e ->
            if notes.SelectionLength=0 && (e.KeyCode=Keys.Enter || e.KeyCode=Keys.Space) then
                disclosureAt notes.SelectionStart |> Option.iter(fun section ->
                    e.SuppressKeyPress <- true
                    toggleSection section))
        let mutable transferText = ""
        let mutable installing = false
        let mutable activeRun = 0
        let mutable activeCancel : (unit -> bool) option = None
        let canInstall r = not SettingsCatalog.packaged && r.digest.IsSome
        let render() =
            let next = newer()
            let isSkipped = next |> Option.exists skipped
            let heading =
                if busy then Strings.Updates.checking elif failed then Strings.Updates.failed
                elif next.IsSome then Strings.Updates.available elif release.IsSome then Strings.Updates.latest
                else Strings.Updates.title
            versions.MinimumSize <- Size(0,max reminders.Height (max current.PreferredHeight target.PreferredSize.Height))
            current.Visible <- not busy
            status.Text <- tr heading
            current.Text <- "v"+AssemblyInfo.informationalVersion+(if next.IsSome then "  →" else "")
            target.Text <- next |> Option.map(fun r -> r.tag) |> Option.defaultValue ""
            target.AccessibleName <- target.Text
            target.Visible <- next.IsSome && not busy
            current.Margin <- Padding(0,0,(if next.IsSome then px 6 else 0),0)
            let body = next |> Option.map(fun r -> notesForLanguage (Localization.current()) r.notes) |> Option.defaultValue ""
            if displayedNotes<>body then
                hover None
                toggled <- Set.empty
                displayedNotes <- body
                formatTogether (fun () ->
                    drawNotes()
                    notes.ScrollToCaret())
            arrangeTools()
            let showNotes = not busy && not (String.IsNullOrWhiteSpace notes.Text)
            readingArea.Visible <- showNotes
            showIndicator (if busy then Checking elif showNotes then Hidden elif failed then Failed
                           elif next.IsNone && release.IsSome then Latest else Hidden)
            syncScroll()
            reminders.Visible <- not busy && next.IsSome && not installing
            previewRow.Visible <- not installing
            progress.Visible <- installing
            manual.Enabled <- not busy && not installing
            previewToggle.Enabled <- not busy && not installing
            download.Enabled <- not installing && not busy
            download.AccessibleDescription <- if not installing && Option.exists canInstall next then tr Strings.Updates.restartHint else ""
            download.Text <- tr (if Option.exists canInstall next then Strings.Updates.install else Strings.Updates.download)
            saveOnly.Visible <- not busy && Option.exists canInstall next && not installing
            saveOnly.Enabled <- not busy
            download.Visible <- not busy && next.IsSome && not installing
            transfer.Text <- transferText
            transfer.Visible <- installing
            cancel.Visible <- installing
            if installing then
                footer.PerformLayout()
                alignProgress()
            reminders.Checked <- next.IsSome && not isSkipped
        reminders.CheckedChanged.Add(fun _ ->
            newer() |> Option.iter(fun r ->
                if reminders.Checked = skipped r then
                    Services.settings.setValue("ignoredReleaseTag",box (if reminders.Checked then "" else r.tag))
                    changed.Trigger()))
        manual.Click.Add(fun _ -> check())
        let openPage url =
            try Diagnostics.Process.Start(url:string) |> ignore
            with _ -> Alert.show AlertKind.Warning (tr Strings.Updates.title) (tr Strings.Diagnostics.releasesHint)
        let openReleasePage r = openPage (releaseUrl r)
        releases.Click.Add(fun _ -> openPage releasesPage)
        let openRelease _ = newer() |> Option.iter openReleasePage
        let cancelDownload() =
            match activeCancel with
            | Some tryCancel when tryCancel() ->
                activeCancel <- None
                installing <- false
                render()
                if download.Visible && download.Enabled then download.Focus() |> ignore
                true
            | _ -> false
        cancel.Click.Add(fun _ -> cancelDownload() |> ignore)
        dialog.FormClosing.Add(fun e ->
            if installing && e.CloseReason=CloseReason.UserClosing then
                if not (cancelDownload()) then e.Cancel <- true)
        dialog.FormClosed.Add(fun _ ->
            activeCancel |> Option.iter (fun tryCancel -> tryCancel() |> ignore)
            activeCancel <- None)
        let runDownload r destination =
            activeRun <- activeRun + 1
            let runId = activeRun
            let cts = new Threading.CancellationTokenSource()
            let ctsLock = obj()
            let mutable ctsDisposed = false
            let cancelToken() =
                lock ctsLock (fun () ->
                    if not ctsDisposed then cts.Cancel())
            let disposeToken() =
                lock ctsLock (fun () ->
                    if not ctsDisposed then
                        ctsDisposed <- true
                        cts.Dispose())
            // 0 = cancellable, 1 = cancelled, 2 = committed
            let mutable phase = 0
            let tryCommit() = Threading.Interlocked.CompareExchange(&phase,2,0) = 0
            let tryCancel() =
                if Threading.Interlocked.CompareExchange(&phase,1,0) = 0 then
                    cancelToken()
                    true
                else false
            activeCancel <- Some tryCancel
            installing <- true
            cancel.Enabled <- true
            targetFraction <- -1.f
            displayedFraction <- 0.f
            transferText <- tr Strings.Updates.connecting
            let labels = [transferText; tr Strings.Updates.verifying; tr Strings.Updates.downloading+" 100%"; tr Strings.Updates.downloading+" 64.0 MiB"]
            let textWidth = labels |> List.map(fun text -> TextRenderer.MeasureText(text,transfer.Font).Width) |> List.max
            let height = max download.Height (cancel.GetPreferredSize(Size.Empty).Height)
            transfer.Size <- Size(textWidth+px 4,height)
            render()
            cancel.Focus() |> ignore
            let invoker = InvokerService.invoker
            let errorText = tr Strings.Updates.installFailed
            let report received total =
                invoker.asyncInvoke(fun () ->
                    if installing && activeRun = runId && not dialog.IsDisposed then
                        if total>0L then
                            let percent = int (min 100L (received*100L/total))
                            let fraction = min 1.f (float32 received / float32 total)
                            if fraction > targetFraction then
                                startFraction <- displayedFraction
                                targetFraction <- fraction
                                elapsed.Restart()
                                animation.Start()
                            transferText <- if percent=100 then tr Strings.Updates.verifying else sprintf "%s %d%%" (tr Strings.Updates.downloading) percent
                            if percent=100 then cancel.Enabled <- false
                        else
                            transferText <- sprintf "%s %.1f MiB" (tr Strings.Updates.downloading) (float received / 1048576.)
                        if transfer.Text<>transferText then transfer.Text <- transferText)
            async {
                let work =
                    match destination with
                    | Some path -> saveWithProgress fetch r r.digest.Value path cts.Token tryCommit report
                    | None -> prepareUpdate fetch r r.digest.Value errorText cts.Token tryCommit report
                let! result = async {
                    try return! Async.Catch work
                    finally disposeToken() }
                invoker.asyncInvoke(fun () ->
                    if activeRun = runId then
                        activeCancel <- None
                        installing <- false
                        if not dialog.IsDisposed && Threading.Volatile.Read(&phase) <> 1 then
                            match result,destination with
                            | Choice1Of2 (),None -> dialog.Close(); Services.program.shutdown()
                            | Choice1Of2 (),Some path ->
                                render()
                                Notice.show (tr Strings.Updates.downloaded) (Path.GetFileName(path))
                            | Choice2Of2 _,_ ->
                                render()
                                use failure = new SettingsAlertDialog(AlertKind.Warning,tr Strings.Updates.title,
                                                    errorText,true,tr Strings.Updates.openRelease,address=releaseUrl r)
                                if failure.ShowDialog(dialog)=DialogResult.OK then openReleasePage r)
            } |> Async.Start
        let chooseDestination r =
            use save = new SaveFileDialog(FileName="WindowTabs-"+r.tag+".exe",DefaultExt="exe",RestoreDirectory=true)
            if save.ShowDialog(dialog)=DialogResult.OK then runDownload r (Some save.FileName)
        saveOnly.Click.Add(fun _ -> newer() |> Option.iter chooseDestination)
        download.Click.Add(fun _ ->
            match newer() with
            | Some r when canInstall r -> runDownload r None
            | _ -> openRelease())
        target.Click.Add(openRelease)
        use subscription = changed.Publish.Subscribe(fun () -> render())
        render()
        ThemeBinding.watch dialog (fun () ->
            SettingsUi.apply dialog
            previewCaption.ForeColor <- (SettingsColors.current()).text
            let palette = SettingsColors.current()
            transfer.ForeColor <- palette.accentText
            releases.LinkColor <- palette.accentText
            target.LinkColor <- palette.accentText
            restyleInPlace (fun () ->
                readingArea.BackColor <- palette.surface
                notes.BackColor <- palette.surface
                for offset,count,_ in links do
                    notes.Select(offset,count)
                    notes.SelectionColor <- palette.accentText))
        dialog.KeyPreview <- true
        dialog.KeyDown.Add(fun e ->
            if e.KeyCode=Keys.Escape then
                e.SuppressKeyPress <- true
                if installing then cancelDownload() |> ignore
                else dialog.Close())
        dialog.Shown.Add(fun _ -> manual.Focus() |> ignore)
        dialog.ShowDialog(owner) |> ignore

    let show (owner:Form) =
        if SettingsCatalog.packaged then SettingRows.run (SettingsCatalog.find "store-updates") |> ignore
        else showWith owner downloadVerified
