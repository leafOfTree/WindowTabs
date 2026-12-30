#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Diagnostics
open System.Drawing
open System.IO
open System.Reflection
open System.Runtime.InteropServices
open System.Threading
open System.Windows.Forms
open Bemo

[<DllImport("gdi32.dll")>]
extern int GetBkColor(IntPtr dc)
[<DllImport("gdi32.dll")>]
extern int GetDCBrushColor(IntPtr dc)

module Timer =
    [<DllImport("winmm.dll")>]
    extern uint32 timeBeginPeriod(uint32 period)

let check condition message = if not condition then failwith message
/// Holds every thread-pool worker while `action` runs, so a placement it submits cannot start
/// before the group thread has finished the operation that submitted it.
let withPoolHeld (action:unit -> unit) =
    let mutable maxWorkers,maxIo = 0,0
    let mutable minWorkers,minIo = 0,0
    ThreadPool.GetMaxThreads(&maxWorkers,&maxIo)
    ThreadPool.GetMinThreads(&minWorkers,&minIo)
    let held = Environment.ProcessorCount
    use hold = new ManualResetEvent(false)
    use started = new CountdownEvent(held)
    check (ThreadPool.SetMinThreads(held,minIo) && ThreadPool.SetMaxThreads(held,maxIo)) "The thread pool could not be limited"
    try
        for _ in 1..held do ThreadPool.QueueUserWorkItem(fun _ -> started.Signal() |> ignore; hold.WaitOne() |> ignore) |> ignore
        check (started.Wait(5000)) "The thread-pool workers did not all start"
        action()
    finally
        hold.Set() |> ignore
        ThreadPool.SetMaxThreads(maxWorkers,maxIo) |> ignore
        ThreadPool.SetMinThreads(minWorkers,minIo) |> ignore
/// Each wait sleeps at least one timer tick; main shortens it to 1ms. At the default 15.6ms a
/// sampled operation's half a dozen waits cost about 95ms and the suite ran past its timeout.
/// Checks the state it saw: asking again after the loop can catch a later, transient change,
/// such as the alignment queued once a group has been restored.
let pumpUntil predicate =
    let timer = Stopwatch.StartNew()
    let mutable satisfied = predicate()
    while not satisfied && timer.ElapsedMilliseconds < 10000L do
        Application.DoEvents()
        Thread.Sleep(1)
        satisfied <- predicate()
    check satisfied "Group operation timed out"

// A separate STA models an application's message pump without taking focus.
type HelperWindow() =
    inherit Form(ShowInTaskbar=false, StartPosition=FormStartPosition.Manual,
                 Location=Point(-20000,-20000), Size=Size(640,480))
    let mutable changes = 0
    let mutable pinned = true
    let mutable delay = 0
    let mutable iconDelay = 0
    let mutable positionPause : (IntPtr * ManualResetEventSlim * ManualResetEventSlim) option = None
    member _.Changes = Volatile.Read(&changes)
    member _.Pinned with set value = pinned <- value
    member _.Delay with set value = delay <- value
    member _.IconDelay with set value = iconDelay <- value
    member _.HoldNextPositionChanged(source,entered,resume) = positionPause <- Some(source,entered,resume)
    override this.CreateParams =
        let parameters = base.CreateParams
        parameters.ExStyle <- parameters.ExStyle ||| 0x08000000 ||| 0x80
        parameters
    override this.WndProc(message:Message byref) =
        if message.Msg = 0x7F && iconDelay > 0 then Thread.Sleep(iconDelay)
        if message.Msg = 0x46 then
            Interlocked.Increment(&changes) |> ignore
            if delay > 0 then Thread.Sleep(delay)
            let position = Marshal.PtrToStructure(message.LParam,typeof<WINDOWPOS>) :?> WINDOWPOS
            position.flags <- position.flags ||| SetWindowPosFlags.SWP_NOACTIVATE
            // Keep maximize tests off screen; measure native synchronization,
            // not full-screen painting or the compositor's transition.
            if pinned && position.IsMove && (position.x > -10000 || position.y > -10000) then
                position.x <- -20000
                position.y <- -20000
            if pinned && position.IsSize then
                position.cx <- min position.cx 660
                position.cy <- min position.cy 500
            Marshal.StructureToPtr(position,message.LParam,false)
        // Let the native position finish before staging the transient stacking order.
        if message.Msg <> 0x2E0 then base.WndProc(&message)
        if message.Msg=0x47 then
            positionPause |> Option.iter(fun (source,entered,resume) ->
                positionPause <- None
                // Owned followers can rise before the worker puts them below the source.
                // HWND_TOP alone can leave the active source above a no-activate follower.
                // Establish the relative order the test needs on hidden desktops too.
                OS().windowFromHwnd(this.Handle).insertAfter(WindowHandleTypes.HWND_TOP)
                OS().windowFromHwnd(source).insertAfter(this.Handle)
                entered.Set()
                resume.Wait())
        // Stand in for a native window that ignores WM_DPICHANGED. Off screen, Windows moves these
        // windows between monitors of different DPI, and a Form then resizes itself and, when the
        // DPI drops, pins MinimumSize to the clamped size, so it no longer takes the group's size.

/// Whether a drop surface shows a place for the drag at the point, asked as a rested pointer is.
let previewed (target:ILayoutDropTarget) (data:obj,pt:Pt) =
    match target.probe(data,pt,fun _ -> 1.0) with
    | Aimed(_,_,shown) -> shown
    | NearStrip _ -> false

let checkEmojiLanguages() =
    let row emoji names keywords : EmojiCatalog.Entry =
        {emoji=emoji; name=names; names=names; keywords=keywords}
    let examples = [|row "a" "grinning face" ""; row "b" "脸|face|visage" ""
                     row "c" "smile" "face"; row "d" "face|脸" ""; row "e" "脸|face" ""|]
    check (EmojiCatalog.find examples 0 " FACE " 0 = [|"b";"d";"e";"a";"c"|])
          "Whole emoji labels should precede partial matches in catalog order"
    check (EmojiCatalog.find examples 0 "smile face" 0 = [|"c"|])
          "Emoji query words can match across names and keywords"
    let bicycle =
        Map.ofList ["en","bicycle";"zh","自行车";"zh-Hant","自行車";"ja","自転車";"ko","자전거";"ar","دراجة"
                    "es","bicicleta";"fr","vélo";"de","Fahrrad";"pt-BR","bicicleta";"it","bicicletta"
                    "nl","fiets";"pl","rower";"id","sepeda";"tr","bisiklet";"vi","xe đạp";"ru","велосипед"
                    "uk","велосипед";"hi","साइकिल";"th","จักรยาน"]
    try
        for code,_,_ in Localization.languages do
            Localization.setPreference code
            let catalog = EmojiCatalog.current()
            let labels = catalog.names.Value.Result
            check (labels.Count=3953 && labels.Values |> Seq.forall (String.IsNullOrWhiteSpace >> not))
                  (code+" has incomplete emoji labels")
            check (EmojiCatalog.displayName labels "🚲"=bicycle.[code]) (code+" uses the wrong emoji language")
            check (EmojiCatalog.displayName labels "custom"="custom") "Arbitrary tab text must keep its own tooltip"
            let rows = catalog.available.Value.Result
            // A row may have no keywords beyond its names. Others match words from both fields.
            check (EmojiCatalog.find rows 0 "clown face" 0 |> Array.tryHead=Some "🤡")
                  (code+" lost an emoji with no extra search terms")
            check (EmojiCatalog.find rows 0 "grin cheerful" 0 |> Array.contains "😀")
                  (code+" did not combine a partial name with a keyword")
            if code="en" then
                for row in rows do
                    let words = row.keywords.Split([|' '|],StringSplitOptions.RemoveEmptyEntries)
                    check (Array.distinct words=words && not (words |> Array.exists row.names.Contains))
                          ("Redundant base emoji keywords for "+row.emoji)
            for name in [bicycle.[code];"bicycle";"自行车"] do
                check (EmojiCatalog.find rows 0 name 0 |> Array.tryHead=Some "🚲")
                      (sprintf "%s did not prioritize the exact emoji name '%s'" code name)
            if code="fr" then
                check (EmojiCatalog.find rows 0 "décollage" 0 |> Array.contains "🚀") "A localized search keyword was lost"
            if code="ar" then
                check (EmojiCatalog.find rows 0 "وجه يقبل" 0 |> Array.tryHead=Some "😗") "Arabic emoji search required diacritics"
            if code="tr" then
                check (EmojiCatalog.find rows 0 "SIRITAN YÜZ" 0 |> Array.tryHead=Some "😀") "Turkish emoji search missed a dotless i"
            if code="id" then
                check (labels.["🔟"]="tombol angka 10") "An untranslated Indonesian keycap slipped through"
            if code="hi" then
                check (labels.["🍎"]="लाल सेब") "An emoji tooltip should not list search synonyms"
    finally Localization.setPreference "system"

let checkWebsitePicker (host:Form) =
    let site = Uri("https://example.com/")
    let pageUrl = Uri(site,"secret?key=42")
    check (WebsiteIcons.imageAddress " example.com/secret?key=42#private "=Some pageUrl) "Full URL lost its path or query"
    let find read url =
        WebsiteIcons.find (fun address limit -> async {
            let! response = read address limit
            return response |> Option.map(fun (location,data) -> location,"",data) }) url
    for invalid in ["";"not a site";"file:///C:/logo.png";"ftp://example.com";"https://user:pass@example.com/"] do
        check ((WebsiteIcons.imageAddress invalid).IsNone) "Website picker accepted credentials or a non-web address"
    check (WebsiteIcons.allowed site (Uri("https://www.example.com/icon.png")) &&
           not(WebsiteIcons.allowed site (Uri("https://example.com.other.invalid/"))) &&
           not(WebsiteIcons.allowed site (Uri("http://example.com/"))) &&
           not(WebsiteIcons.allowed site (Uri("https://example.com:8443/")))) "Unsafe site icon redirect"
    for input in ["http://example.com";"http://example.com/logo.png";"localhost";"https://localhost./"
                  "https://test.localhost";"127.0.0.2";"127.1";"2130706433";"0.0.0.0";"https://[::1]/"
                  "https://[::ffff:127.0.0.1]/image.png";"https://[::]/"] do
        check ((WebsiteIcons.imageAddress input).IsNone) ("Unsafe website address: "+input)
    let ip (value:string) = System.Net.IPAddress.Parse value
    for address in ["10.1.2.3";"192.168.1.1";"172.16.1.2";"198.18.0.1";"fd00::1"] do
        let image = Uri(site,"a.png?q=42")
        check (WebsiteIcons.endpoint image [|ip address|] = Some image)
              "Icon lookup replaced the hostname or lost the image query"
    let multi = Uri("https://example.com:8443/a.png?q=42")
    check (WebsiteIcons.endpoint multi [|ip "fd00::1";ip "10.0.0.1"|] = Some multi)
          "Icon lookup pinned one DNS answer or changed the port"
    check ((WebsiteIcons.endpoint site [||]).IsNone) "Empty DNS answer accepted"
    for address in ["127.0.0.1";"127.1.2.3";"::1";"::ffff:127.0.0.1"] do
        check ((WebsiteIcons.endpoint site [|ip "10.0.0.1";ip address|]).IsNone) "Mixed DNS answers allowed loopback"
    let png color =
        use image = new Bitmap(16,16)
        use g = Graphics.FromImage image
        g.Clear color
        use stream = new MemoryStream()
        image.Save(stream,Imaging.ImageFormat.Png)
        stream.ToArray()
    let red,blue = png Color.Red,png Color.Blue
    let svg body = Text.Encoding.UTF8.GetBytes ($"""<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" viewBox="0 0 16 16">{body}</svg>""")
    let mark = svg """<title>Test</title><path d="M2 2H14V14H2Z" fill="#858585"/><path d="M6 6H14V14H6Z" fill="#F5F5F5"/>"""
    let svgSite = Uri("https://windowtabs.app/")
    let svgUrl = Uri(svgSite,"assets/site/logo.svg")
    let siteIcon bytes =
        let read (url:Uri) _ = async {
            if url=svgSite then return Some(url,Text.Encoding.UTF8.GetBytes """<link rel="icon" href="assets/site/logo.svg">""")
            elif url=svgUrl then return Some(url,bytes)
            else return Some(url,red) }
        (find read svgSite |> Async.RunSynchronously).Value
    let rendered = siteIcon mark
    use svgStream = new MemoryStream(rendered.light)
    use logo = new Bitmap(svgStream)
    check (logo.Width=256 && logo.GetPixel(0,0).A=0uy && logo.GetPixel(64,64).R=133uy && logo.GetPixel(160,160).R=245uy)
          "SVG website icon lost its viewBox, transparent background or path colors"
    let encoded = WebsiteIcons.fromBase64 ("data:image/svg+xml;base64,"+Convert.ToBase64String mark)
    check (encoded.IsSome && encoded.Value.direct && encoded.Value.light=rendered.light) "Base64 SVG was not rasterized"
    for bad in [svg "<script/>";svg """<image href="https://example.com/file"/>""";svg "";svg "<g>"
                Text.Encoding.UTF8.GetBytes """<!DOCTYPE svg><svg xmlns="http://www.w3.org/2000/svg"><rect width="5" height="5"/></svg>"""] do
        check ((WebsiteIcons.normalize bad).IsNone && (siteIcon bad).light=(WebsiteIcons.normalize red).Value)
              "Invalid or unsupported SVG blocked the fallback icon"
    let directUrl = Uri("https://avatars.example.com/u/123?v=4&size=64")
    let imageRequests = ResizeArray<Uri>()
    let readImage (url:Uri) limit = async {
        imageRequests.Add url
        check (limit=4*1024*1024+1) "Unbounded image download"
        return Some(url,blue) }
    let imageResult = find readImage directUrl |> Async.RunSynchronously
    check (imageResult.Value.direct && List.ofSeq imageRequests=[directUrl]) "Extensionless image fetched twice or treated as a page"
    for width,height in [800,400;400,800] do
        use original = new Bitmap(width,height)
        use graphics = Graphics.FromImage(original)
        graphics.Clear(Color.Red)
        use stream = new MemoryStream((WebsiteIcons.fromBitmap original).Value.light)
        use scaled = new Bitmap(stream)
        use icon = GroupIconFile.picture scaled
        use square = icon.ToBitmap()
        let center = square.Width/2
        let top = square.GetPixel(center,center/4).A
        let left = square.GetPixel(center/4,center).A
        check (scaled.Width*height=scaled.Height*width && square.GetPixel(center,center).R=255uy &&
               (if width>height then top=0uy && left=255uy else left=0uy && top=255uy))
              "Non-square image was stretched or cropped"
    let html = """<!-- <link rel=icon href=/comment.png> -->
        <script>var sample = '<link rel=icon href=/script.png>';</script>
        <link rel="icon" href="https://other.invalid/tracker.png">
        <link rel=apple-touch-icon href=/apple.png>
        <LINK HREF='assets/mark.png?a=1&amp;b=2' REL='shortcut ICON'>"""
    let requests = ResizeArray<Uri>()
    let read (url:Uri) _ = async {
        requests.Add url
        if url=site then return Some(Uri(site,"start/"),Text.Encoding.UTF8.GetBytes html)
        elif url.AbsolutePath="/favicon.ico" then return Some(url,Text.Encoding.UTF8.GetBytes "not a picture")
        else return Some(url,red) }
    let found = find read site |> Async.RunSynchronously
    check (found.IsSome && found.Value.dark.IsNone && List.ofSeq requests=[site;Uri(site,"start/assets/mark.png?a=1&b=2")])
          "Website icon fallback ignored relative links, declared a wrong origin or downloaded extra resources"
    let lookup address markup =
        requests.Clear()
        let read (url:Uri) _ = async {
            requests.Add url
            if url=address then return Some(url,Text.Encoding.UTF8.GetBytes(markup:string))
            elif url.AbsolutePath.Contains("dark") then return Some(url,blue)
            else return Some(url,red) }
        (find read address |> Async.RunSynchronously).Value
    let disguised = lookup (Uri(site,"folder/image.png?x=1")) """<html><link rel="icon" href="page.ico"></html>"""
    check (not disguised.direct && requests.[1]=Uri(site,"folder/page.ico")) "Image suffix overrode page content"
    let variants = lookup site """<link rel="icon" href="/fallback.png">
        <link rel="icon" href="/16.png"><link rel="icon" href="/32.png"><link rel="icon" href="/64.png">
        <link rel="icon" media="(prefers-color-scheme: dark)" href="/dark.png">
        <link rel="icon" media="screen and (prefers-color-scheme:light)" href="/light.png">"""
    check (variants.dark.IsSome && List.ofSeq requests=[site;Uri(site,"light.png");Uri(site,"dark.png")])
          "The site’s light and dark icons should take precedence over its default"
    let shared = lookup site """<link rel="icon" href="/same.png">
        <link rel="icon" media="(prefers-color-scheme: dark)" href="/same.png">"""
    check (shared.dark.IsNone && List.ofSeq requests=[site;Uri(site,"same.png")])
          "A shared image was requested twice or offered as two distinct versions"
    let github = lookup (Uri("https://github.com/")) "<html></html>"
    check (github=variants && List.ofSeq requests=[Uri("https://github.com/");Uri("https://github.githubassets.com/favicons/favicon.png");Uri("https://github.githubassets.com/favicons/favicon-dark.png")])
          "GitHub's theme-specific assets should be fetched without running page scripts"
    let similar = Uri("https://github.com.example.org/")
    let fallback = lookup similar """<link rel="icon" media="(prefers-color-scheme: dark)" href="https://github.githubassets.com/favicons/favicon-dark.png">"""
    check (fallback.dark.IsNone && List.ofSeq requests=[similar;Uri(similar,"favicon.ico")])
          "Another site reached the GitHub asset host or missed its own default icon"

    let folder = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))
    let calls = Collections.Concurrent.ConcurrentQueue<Uri*CancellationToken>()
    let fetch (url:Uri) token = async {
        calls.Enqueue(url,token)
        if url.Host="old.example" then
            do! Async.Sleep 350
            return Some {variants with light=blue;dark=None}
        elif url.Host="missing.example" then return None
        elif url.Host="pair.example" then return Some variants
        elif url=directUrl then return! find readImage url
        else return found }
    let mutable clip = DataObject()
    let picker = WebsiteIconPicker(fetch,folder,clipboard=(fun () -> clip :> System.Windows.Forms.IDataObject)) :> IWebsiteIconPicker
    use timer = new System.Windows.Forms.Timer(Interval=40)
    let timeout = Stopwatch.StartNew()
    let mutable step = 0
    let mutable ready = 0L
    let mutable problem = None
    let snapshot (form:Form) name =
        use image = new Bitmap(form.Width,form.Height)
        form.DrawToBitmap(image,Rectangle(Point.Empty,form.Size))
        image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","website-"+name+".png"),Imaging.ImageFormat.Png)
    timer.Tick.Add(fun _ ->
        for form in Application.OpenForms |> Seq.cast<Form> |> Seq.toArray do
            if form.Text=(tr Strings.TabMenu.websiteIcons).TrimEnd('…') then
                let fail message = problem <- Some message; form.Close()
                try
                    let address = form.Controls.Find("website-address",true).[0] :?> TextBox
                    let get = form.Controls.Find("get-website-icon",true).[0] :?> Button
                    let status = form.Controls.Find("website-status",true).[0]
                    let pasteText (text:string) =
                        clip <- DataObject()
                        clip.SetText(text)
                        address.Paste()
                    if timeout.ElapsedMilliseconds>6000L then fail (sprintf "Website picker timed out at step %d" step)
                    else
                        match step with
                        | 0 ->
                            let globe = form.Controls.Find("website-preview",true).[0]
                            let mutable invalidations = 0
                            globe.Invalidated.Add(fun _ -> invalidations <- invalidations+1)
                            for c in "example.com" do address.AppendText(string c)
                            check (invalidations=0 && get.Enabled) "Typing repainted the unchanged website icon placeholder"
                            let initial = form.ClientSize
                            let single = address.Height
                            let longUrl = "https://example.com/" + String.replicate 100 "abcdefghij"
                            address.Text <- longUrl
                            let fifth = address.GetFirstCharIndexFromLine(4)
                            let extra = address.GetPositionFromCharIndex(fifth).Y - address.GetPositionFromCharIndex(0).Y - single
                            check (address.Height=single+extra && form.ClientSize.Height=initial.Height+extra &&
                                   address.Text=longUrl && get.Height<=Dpi.scale 36)
                                  "Long URL did not wrap to four visible lines with a compact fetch button"
                            snapshot form "long-url"
                            if SystemInformation.MouseWheelScrollLines<>0 then
                                WinUserApi.SendMessage(address.Handle,0x020A,IntPtr(-120 <<< 16),IntPtr.Zero) |> ignore
                                check (address.GetCharIndexFromPosition(Point.Empty)>0) "Long URL did not scroll"
                            address.Clear()
                            check (address.Height=single && form.ClientSize=initial) "Clearing the URL left the picker expanded"
                            address.Text <- "file:///C:/logo.png"
                            get.PerformClick()
                            check (status.Text=tr Strings.TabMenu.invalidWebsite && calls.IsEmpty) "Invalid address contacted a site"
                            check calls.IsEmpty "Typing a website address sent a request"
                            for blocked in ["http://example.com";"https://127.0.0.1/logo.png"] do
                                pasteText blocked
                                check (calls.IsEmpty && status.Text=tr Strings.TabMenu.invalidWebsite) "Blocked paste started a request"
                            pasteText "old.example"
                            step <- 1
                        | 1 when calls.Count=1 ->
                            pasteText "https://missing.example/"
                            check ((snd (calls.ToArray().[0])).IsCancellationRequested) "Pasting a new address did not cancel the old request"
                            step <- 2
                        | 2 when status.Text=tr Strings.TabMenu.websiteUnavailable ->
                            snapshot form "error"
                            pasteText " example.com/secret?key=42#private "
                            step <- 3
                        | 3 when status.Text="example.com" ->
                            ready <- timeout.ElapsedMilliseconds
                            step <- 4
                        | 4 when timeout.ElapsedMilliseconds-ready>400L ->
                            timer.Stop()
                            check (not (form.Controls.Find("website-auto",true).[0].Visible)) "A single icon offered duplicate theme choices"
                            check (calls.Count=3 && fst (calls.ToArray().[2])=pageUrl && status.Text="example.com")
                                  "An outdated request replaced the preview or the page URL was truncated"
                            check (not(Directory.Exists folder)) "Previewing a website icon saved it without confirmation"
                            check (address.Text.Contains("secret?key=42")) "The picker discarded the full URL"
                            form.AcceptButton.PerformClick()
                        | 5 ->
                            address.Text <- "pair.example"
                            get.PerformClick()
                            step <- 6
                        | 6 when status.Text="pair.example" ->
                            timer.Stop()
                            let radio name = form.Controls.Find(name,true).[0] :?> RadioButton
                            check ((radio "website-auto").Visible && (radio "website-auto").Checked) "Both icons should be available with automatic switching selected"
                            snapshot form "choices"
                            (radio "website-dark").PerformClick()
                            check ((radio "website-dark").Checked && not (radio "website-auto").Checked) "Manual selection did not replace automatic switching"
                            form.AcceptButton.PerformClick()
                        | 7 ->
                            check (form.Controls.Find("image-mode",true).Length=0 && form.Controls.Find("website-mode",true).Length=0)
                                  "Website and image addresses should share one input"
                            pasteText (directUrl.AbsoluteUri+"#fragment")
                            step <- 8
                        | 8 when status.Text=directUrl.Host ->
                            timer.Stop()
                            check (calls.Count=5 && fst (calls.ToArray().[4])=directUrl && imageRequests.Count=2)
                                  "The direct request lost its path or used the website lookup"
                            snapshot form "direct"
                            form.AcceptButton.PerformClick()
                        | 9 ->
                            timer.Stop()
                            let paste (format:string) (value:obj) =
                                clip <- DataObject()
                                clip.SetData(format,false,value)
                                address.Paste()
                            let valid() =
                                check (address.Text="" && status.Text=tr Strings.TabMenu.imageAddress && form.AcceptButton<>get && calls.Count=5)
                                      "Clipboard image did not preview locally"
                            use stream = new MemoryStream(red)
                            paste DataFormats.Bitmap (new Bitmap(stream))
                            valid()
                            address.Text <- "other.example"
                            check (status.Text=tr Strings.TabMenu.imageHint && form.AcceptButton=get && get.Enabled)
                                  "Editing a link left the previous picture active"
                            paste DataFormats.UnicodeText "data:image/png;base64,invalid!"
                            check (status.Text=tr Strings.TabMenu.imageUnavailable && form.AcceptButton=get) "Invalid Base64 kept a stale image"
                            paste DataFormats.UnicodeText (Convert.ToBase64String red)
                            valid()
                            paste DataFormats.UnicodeText "data:image/svg+xml;base64,PHN2Zy8+"
                            check (status.Text=tr Strings.TabMenu.svgUnsupported) "Encoded SVG missed the format hint"
                            paste "PNG" stream
                            valid()
                            paste DataFormats.UnicodeText ("data:image/png;base64,"+String(' ',9000)+Convert.ToBase64String blue)
                            valid()
                            snapshot form "paste"
                            form.AcceptButton.PerformClick()
                        | 10 ->
                            timer.Stop()
                            use wide = new Bitmap(800,400)
                            use g = Graphics.FromImage(wide)
                            g.Clear Color.SteelBlue
                            g.FillRectangle(Brushes.Orange,400,0,400,400)
                            g.FillEllipse(Brushes.White,545,145,110,110)
                            use png = new MemoryStream()
                            wide.Save(png,Imaging.ImageFormat.Png)
                            clip <- DataObject()
                            clip.SetData("PNG",false,png)
                            address.Paste()
                            let crop = form.Controls.Find("website-crop",true).[0] :?> WebsiteCrop
                            check (crop.Visible && crop.Selection=Rectangle(200,0,400,400)) "Expected centered original-resolution crop"
                            let mouse name x y =
                                let methodInfo = typeof<WebsiteCrop>.GetMethod(name,[|typeof<MouseEventArgs>|])
                                methodInfo.Invoke(crop,[|box (MouseEventArgs(MouseButtons.Left,1,x,y,0))|]) |> ignore
                            use painted = new Bitmap(crop.Width,crop.Height)
                            let checkPreview expected =
                                crop.DrawToBitmap(painted,crop.ClientRectangle)
                                let color = painted.GetPixel(crop.Width-Dpi.scale 40,Dpi.scale 40)
                                check (color.ToArgb()=expected) "Scaled crop preview did not follow the source selection"
                            let width = crop.Width-Dpi.scale 168
                            let x,y = Dpi.scale 8+width/2,crop.Height/2
                            mouse "OnMouseDown" x y
                            mouse "OnMouseMove" (x+width) y
                            mouse "OnMouseUp" (x+width) y
                            check (crop.Selection=Rectangle(400,0,400,400)) "Dragging did not clamp to the right edge"
                            checkPreview (Color.White.ToArgb())
                            let r,t = Dpi.scale 8+width,y-width/4
                            mouse "OnMouseDown" r t
                            mouse "OnMouseMove" (r-width/8) (t+width/8)
                            mouse "OnMouseUp" (r-width/8) (t+width/8)
                            let box = crop.Selection
                            check (box.Width=box.Height && abs(box.Width-300)<5 && box.X=400 && box.Bottom=400) "Corner drag lost the opposite corner"
                            let toggle = form.Controls.Find("website-crop-toggle",true).[0] :?> SettingsToggle
                            check (toggle.Checked && toggle.Visible) "Inline cropping should default to on"
                            check (toggle.Right=crop.Width && toggle.Bottom=crop.Height) "Crop toggle lost its bottom-right alignment"
                            toggle.Focus() |> ignore
                            let click = typeof<Control>.GetMethod("OnMouseClick",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
                            click.Invoke(toggle,[|MouseEventArgs(MouseButtons.Left,1,5,5,0) :> obj|]) |> ignore
                            check (crop.Focused && not toggle.Focused) "Mouse click left focus on the crop switch"
                            toggle.Checked <- false
                            snapshot form "full"
                            toggle.Checked <- true
                            check (crop.Selection=box) "Full-image toggle lost the selection"
                            checkPreview (Color.Orange.ToArgb())
                            snapshot form "crop"
                            form.AcceptButton.PerformClick()
                        | _ -> ()
                with ex -> fail ex.Message)
    let choose() =
        let mutable result = None
        picker.Choose(fun path -> result <- Some path)
        let window = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Text=(tr Strings.TabMenu.websiteIcons).TrimEnd('…'))
        check (host.Enabled && not window.Modal && window.ShowInTaskbar && window.MinimizeBox && window.TopMost)
              "The topmost picker must leave the browser usable and support minimizing"
        host.Activate()
        Application.DoEvents()
        check window.Visible "Switching windows dismissed the website picker"
        window.Activate()
        timer.Start()
        pumpUntil(fun () -> window.IsDisposed)
        result
    try
        let path = choose()
        check (problem.IsNone && path.IsSome) (defaultArg problem "Website icon was not saved")
        check (Directory.GetFiles(folder).Length=1 && Path.GetFileNameWithoutExtension(path.Value).Length=64)
              "Saving a website icon should leave just its content-addressed PNG"
        check (GroupIconFile.recentName folder path.Value="example.com") "Recent website icon should show only the domain"
        check (GroupIconFile.recentName folder "Sample.exe"="Sample") "Application icon kept the executable extension"
        use saved = new Bitmap(path.Value)
        check (saved.GetPixel(2,2).ToArgb()=Color.Red.ToArgb()) "Website picker saved the wrong preview"
        step <- 5
        timeout.Restart()
        let chosen = choose()
        check (problem.IsNone && chosen.IsSome && chosen.Value.EndsWith(".fixed.png")) (defaultArg problem "The fixed choice was not saved")
        check (GroupIconFile.recentName folder chosen.Value="pair.example") "Manual website icon lost its domain"
        use manual = new Bitmap(chosen.Value)
        check (manual.GetPixel(2,2).ToArgb()=Color.Blue.ToArgb() && Directory.GetFiles(folder).Length=2) "Manual choice saved the other version"
        let automatic = (WebsiteIcons.save folder WebsiteIcons.Automatic variants).Value
        use normal = new Bitmap(automatic)
        use alternate = new Bitmap(GroupIconFile.darkPath automatic)
        check (normal.GetPixel(2,2).ToArgb()=Color.Red.ToArgb() && alternate.GetPixel(2,2).ToArgb()=Color.Blue.ToArgb() &&
               Directory.GetFiles(folder).Length=4) "Automatic mode should save both images without changing the single icon"
        step <- 7
        timeout.Restart()
        let directPath = choose()
        check (problem.IsNone && directPath=chosen && Directory.GetFiles(folder).Length=4)
              (defaultArg problem "The direct picture did not reuse the same fixed image")
        check (GroupIconFile.recentName folder directPath.Value=directUrl.Host) "Image name included the path or query"
        step <- 9
        timeout.Restart()
        let pasted = choose()
        check (problem.IsNone && pasted=chosen) (defaultArg problem "Pasting lost the original image colors")
        check (GroupIconFile.recentName folder pasted.Value=tr Strings.TabMenu.customImage) "Base64 source name was not updated"
        GroupIconFile.recordName pasted.Value "clipboard"
        check (GroupIconFile.recentName folder pasted.Value=tr Strings.TabMenu.pastedImage) "Clipboard label was not localized"
        step <- 10
        timeout.Restart()
        let cropped = choose()
        check (problem.IsNone && cropped.IsSome) (defaultArg problem "Crop was not saved")
        use final = new Bitmap(cropped.Value)
        check (final.Size=Size(256,256) && final.GetPixel(20,20).R>240uy && final.GetPixel(170,85).B>240uy)
              "Saved image did not match the selected source pixels"
    finally
        if Directory.Exists folder then Directory.Delete(folder,true)

let checkEmojiPicker setPickerIcon =
    let area = Rectangle(-1280,100,1280,900)
    let pickerSize = Size(360,340)
    check (EmojiPicker.Center(pickerSize,area)=Point(-820,380)) "Emoji picker is not centered on its monitor"
    let favorites = EmojiChoice.favorites
    check (favorites.Length=100 && Array.distinct favorites=favorites && Array.forall EmojiChoice.valid favorites)
          "The single-page emoji grid needs 100 distinct usable icons"
    use sheet = Bemo.Win32.Forms.EmojiBitmap.RenderGrid(favorites,10,30)
    for index in [0;9;10;99] do
        use single = Bemo.Win32.Forms.EmojiBitmap.Render(favorites.[index],30)
        let left,top = index%10*30,index/10*30
        for x in 0..29 do
            for y in 0..29 do
                check (sheet.GetPixel(left+x,top+y)=single.GetPixel(x,y)) "Emoji grid cell differs from its standalone icon"
    for emoji in ["🚀";"👩🏽‍💻";"🇬🇧";"1️⃣";"❤️"] do
        check (EmojiChoice.valid emoji) (sprintf "The picker rejected %s" emoji)
    check (not (EmojiChoice.valid "🚀🚀") && not (EmojiChoice.valid "example")) "The picker accepted multiple icons or ordinary text"
    for text,expected in [" 工作区","工";"Notes","N";"👩🏽‍💻 team","👩🏽‍💻";"e\u0301cole","e\u0301"] do
        check (EmojiChoice.first text=Some expected && EmojiChoice.valid expected) "Custom icon lost its first character"
    let ink (bitmap:Bitmap) =
        seq { for y in 0..bitmap.Height-1 do
                  for x in 0..bitmap.Width-1 do yield int (bitmap.GetPixel(x,y).A) } |> Seq.sum
    for glyph in ["A";"工";"1";"1️⃣"] do
        use icon = Bemo.Win32.Forms.EmojiBitmap.Render(glyph,64)
        use regular = Bemo.Win32.Forms.EmojiBitmap.RenderGrid([|glyph|],1,64)
        if glyph="1️⃣" then check (ink icon=ink regular) "Keycap emoji should retain its original weight"
        else check (ink icon>ink regular) ("Expected a bold character icon for "+glyph)
    use letter = (GroupIconFile.load (EmojiChoice.prefix+"工")).Value
    use rocket = (GroupIconFile.load (EmojiChoice.prefix+"🚀")).Value
    use image = rocket.ToBitmap()
    check (seq {for x in 0..4..image.Width-1 do for y in 0..4..image.Height-1 do yield image.GetPixel(x,y)}
           |> Seq.exists(fun p -> p.A>128uy && abs(int p.R-int p.B)>40)) "The Windows emoji icon lost its colour layers"
    use input = new EmojiInput(Text="🚀",Width=160,BorderStyle=BorderStyle.None)
    input.Text <- "🚀🚀"
    use painted = new Bitmap(input.Width,input.Height)
    input.DrawToBitmap(painted,input.ClientRectangle)
    check (seq {for x in 0..painted.Width-1 do for y in 0..painted.Height-1 do yield painted.GetPixel(x,y)}
           |> Seq.exists(fun p -> abs(int p.R-int p.B)>60)) "Pasted emoji lost its colour in the input"
    check (painted.GetPixel(painted.Width-5,painted.Height/2).ToArgb()=input.BackColor.ToArgb()) "The unused input area had a black background"
    let second = input.GetPositionFromCharIndex(2).X
    check (second>0 && (seq {for x in second..painted.Width-1 do for y in 0..painted.Height-1 do yield painted.GetPixel(x,y)}
                        |> Seq.exists(fun p -> abs(int p.R-int p.B)>60))) "Second emoji lost its colour"
    use host = new Form(ShowInTaskbar=false)
    host.Controls.Add input
    host.Show()
    checkWebsitePicker host
    input.Clear()
    input.BackColor <- Color.FromArgb(37,37,37)
    input.Focus() |> ignore
    WinUserApi.SendMessage(input.Handle,WindowMessages.WM_CHAR,IntPtr(int 'A'),IntPtr.Zero) |> ignore
    input.Update()
    input.DrawToBitmap(painted,input.ClientRectangle)
    check (input.Visible && input.Text="A" && painted.GetPixel(painted.Width-4,painted.Height/2).ToArgb()=input.BackColor.ToArgb())
          "Typing in the dark emoji editor lost its background or left drawing disabled"
    input.Text <- "A👌B"
    for index in [1;3;4;0] do
        input.Select(index,0)
        let before = (SettingsCaret.position input).Value.X
        input.DrawToBitmap(painted,input.ClientRectangle)
        check ((SettingsCaret.position input).Value.X=before && input.SelectionStart=index) "Painting moved the insertion caret"
    input.Text <- "❤️"
    input.Focus() |> ignore
    input.Select(input.TextLength,0)

    input.DrawToBitmap(painted,input.ClientRectangle)
    let caret = (SettingsCaret.position input).Value
    let red = [for x in 0..painted.Width-1 do
                   if seq {0..painted.Height-1} |> Seq.exists(fun y ->
                       let pixel = painted.GetPixel(x,y)
                       int pixel.R-int pixel.G>60) then yield x]
    check (not red.IsEmpty && List.max red<caret.X) (sprintf "The pasted heart should end before the insertion caret (ink=%A, caret=%d)" red caret.X)
    input.Text <- "👌"
    input.Select(input.TextLength,0)
    input.DrawToBitmap(painted,input.ClientRectangle)
    let rows = [for y in 0..painted.Height-1 do
                    if seq {0..painted.Width-1} |> Seq.exists(fun x ->
                        let pixel = painted.GetPixel(x,y)
                        int pixel.R-int pixel.B>60) then yield y]
    check (rows.Length>=input.Font.Height/2) "The OK hand shrank to a dot in the editor"
    let choices = ResizeArray<string>()
    let switched = Event<unit>()
    let mutable activeTab = IntPtr(101)
    let order = { new ICellOutput<List2<IntPtr>> with
                      member _.changed = switched.Publish
                      member _.value = List2([activeTab]) }
    let opening = Stopwatch.StartNew()
    (EmojiPicker() :> IEmojiPicker).Choose(host,choices.Add,Some order)
    printfn "METRIC emoji-open=%dms" opening.ElapsedMilliseconds
    let annotations = EmojiCatalog.current()
    check (not annotations.available.IsValueCreated) "Opening the picker started a complete emoji scan"
    use picker = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Visible && f.Text=tr Strings.TabMenu.setTabIcon)
    check (not picker.Modal && host.Enabled) "The icon picker blocked the tab menu"
    let rec descendants (control:Control) = seq {
        for child in control.Controls |> Seq.cast<Control> do
            yield child
            yield! descendants child }
    let controls = descendants picker |> List.ofSeq
    let tiles = controls |> List.choose(function :? Button as b when EmojiChoice.favorites |> Array.contains b.AccessibleName -> Some b | _ -> None)
    let limit = Stopwatch.StartNew()
    while limit.ElapsedMilliseconds<5000L && tiles |> List.exists(fun b -> isNull b.Image) do
        Application.DoEvents()
        Thread.Sleep(5)
    check (tiles.Length=100 && tiles |> List.forall(fun b -> not (isNull b.Image))) "Colour grid did not finish loading"
    let search = controls |> List.pick(function :? TextBox as t when t.AccessibleName=tr Strings.TabMenu.searchEmoji -> Some t | _ -> None)
    let category index =
        controls |> List.pick(function :? Button as b when b.AccessibleName=tr Strings.TabMenu.emojiCategories.[index] -> Some b | _ -> None)
    let scrollbar = controls |> List.pick(function :? SettingsScrollBar as bar -> Some bar | _ -> None)
    let waitFor predicate =
        let watch = Stopwatch.StartNew()
        while watch.ElapsedMilliseconds<8000L && not (predicate()) do
            Application.DoEvents()
            Thread.Sleep(5)
        check (predicate()) "Emoji grid did not finish updating"
    waitFor (fun () -> [0..7] |> List.forall(fun i -> not (isNull (category i).Image)))
    check (search.PointToScreen(Point.Empty).Y < (category 0).PointToScreen(Point.Empty).Y) "Global search belongs above categories"
    search.Text <- "rocket"
    search.Text <- "face"
    search.Text <- "火箭"
    waitFor (fun () -> tiles.Head.AccessibleName="🚀" && not (isNull tiles.Head.Image))
    check (tiles.Head.AccessibleDescription=EmojiCatalog.displayName annotations.names.Value.Result "🚀") "Expected a localized rocket tooltip"
    let catalog = annotations.available.Value.Result
    printfn "METRIC emoji-supported=%d" catalog.Length
    check (catalog |> Array.forall(fun row -> EmojiChoice.valid row.emoji)) "An available emoji cannot be used as an icon"
    search.Text <- "RoCkEt"
    check (tiles.Head.AccessibleName="🚀") "English emoji search missed the exact name"
    search.Text <- "no_such_emoji"
    check (tiles |> List.forall(fun t -> not t.Visible)) "Empty search retained old tiles"
    (category 2).PerformClick()
    check (not scrollbar.Visible && search.Text="") "Curated people should fit one page"
    for i in 1..7 do
        let page = EmojiCatalog.find catalog i "" 0
        check (page.Length>0 && page.Length<=100) "Each curated category should fit one page"
    let heading = controls |> List.pick(function :? Label as l when l.Text=tr Strings.TabMenu.emojiCategories.[2] -> Some l | _ -> None)
    check (not heading.UseMnemonic) "Category titles must display literal ampersands"
    let people = EmojiCatalog.find catalog 2 "" 0
    check (Array.contains "💃" people && Array.contains "🏊" people) "People should include common actions"
    check (Array.contains "👍" people && not (Array.contains "👍🏽" people)) "Default people should collapse skin tones"
    let medium = EmojiCatalog.find catalog 2 "" 3
    check (Array.contains "👍🏽" medium && not (Array.contains "👍" medium)) "Skin tone did not replace the default"
    check (Strings.TabMenu.emojiCategories.Length=8 && tiles.Head.BackColor=picker.BackColor) "Expected eight categories and a flat grid"
    let thumbs = EmojiCatalog.find catalog 5 "thumbs up" 3
    check (Array.contains "👍" thumbs && Array.contains "👍🏽" thumbs) "Full search should include all supported tones"
    check (EmojiCatalog.find catalog 0 "🦷" 0 = [|"🦷"|]) "Search missed an emoji outside the curated categories"
    search.Text <- "face"
    let matches = EmojiCatalog.find catalog 0 "face" 0
    check scrollbar.Visible "Full catalog search should scroll"
    WinUserApi.SendMessage(scrollbar.Handle,0x0100,IntPtr(int Keys.Down),IntPtr.Zero) |> ignore
    check (tiles.Head.AccessibleDescription=EmojiCatalog.displayName annotations.names.Value.Result matches.[10]) "Scrolled emoji tooltip is stale"
    check (tiles.Head.AccessibleName=matches.[10]) "The next emoji row was not displayed"
    (category 2).PerformClick()
    let swatch = controls |> List.find(fun c -> c.AccessibleName=tr Strings.TabMenu.emojiTones.[3]) :?> Button
    swatch.PerformClick()
    check (not scrollbar.Visible && tiles.Head.AccessibleName=medium.[0]) "Changing tone should reset the grid"
    (category 0).PerformClick()
    check (tiles |> List.map(fun b -> b.AccessibleName) |> List.toArray = favorites) "Returning home lost the original 100 emoji"
    for emoji in EmojiChoice.favorites.[0..1] do
        let tile = controls |> List.find(fun c -> c.AccessibleName=emoji) :?> Button
        tile.PerformClick()
    check (List.ofSeq choices=List.ofArray EmojiChoice.favorites.[0..1]) "The picker must apply two clicks during one visit"
    let editor = controls |> List.find(fun c -> c :? EmojiInput)
    editor.Focus() |> ignore
    let hasSelection emoji =
        let tile = controls |> List.find(fun c -> c.AccessibleName=emoji)
        use shot = new Bitmap(tile.Width,tile.Height)
        tile.DrawToBitmap(shot,tile.ClientRectangle)
        let accent = (SettingsColors.current()).accent
        [0..Dpi.scale 2] |> List.exists(fun y -> shot.GetPixel(tile.Width/2,y).ToArgb()=accent.ToArgb())
    check (hasSelection EmojiChoice.favorites.[1] && not (hasSelection EmojiChoice.favorites.[0])) "Only the latest emoji should stay outlined after focus moves"
    let field = editor :?> EmojiInput
    let originalBackground = field.BackColor
    field.BackColor <- Color.FromArgb(37,37,37)
    use surface = field.CreateGraphics()
    let dc = surface.GetHdc()
    try
        let brush = WinUserApi.SendMessage(field.Parent.Handle,WindowMessages.WM_CTLCOLOREDIT,dc,field.Handle)
        let expected = ColorTranslator.ToWin32(field.BackColor)
        check (brush=WinGdiApi.GetStockObject(18) && GetBkColor(dc)=expected && GetDCBrushColor(dc)=expected)
              "Native EDIT used a different background before the buffered paint"
    finally
        surface.ReleaseHdc(dc)
        field.BackColor <- originalBackground
    field.Text <- "👌"
    field.Text <- "iiiiii"
    field.SelectAll()
    let getStyle = typeof<Control>.GetMethod("GetStyle",BindingFlags.Instance ||| BindingFlags.NonPublic)
    check (field.SelectionLength=6 && not (unbox<bool> (getStyle.Invoke(field,[|box ControlStyles.UserPaint|]))))
          "Selecting ordinary text must use the native EDIT layout after replacing emoji"
    field.Select(field.TextLength,0)
    field.Update()
    use narrow = new Bitmap(field.Width,field.Height)
    field.DrawToBitmap(narrow,field.ClientRectangle)
    let caretX = (SettingsCaret.position field).Value.X
    let lastInk =
        seq { for x in 0..narrow.Width-1 do
                  for y in 0..narrow.Height-1 do
                      if TextContrast.ratio (narrow.GetPixel(x,y)) field.BackColor > 2.0 then yield x }
        |> Seq.max
    check (caretX>lastInk && caretX-lastInk<=Dpi.scale 4)
          (sprintf "Narrow text ends at %d but the caret is at %d" lastInk caretX)
    editor.Text <- "工作"
    check (not (hasSelection EmojiChoice.favorites.[1])) "Typing a new icon left the previous emoji selected"
    check (choices.Count=5 && choices.[4]="工" && editor.Text="工作") "Typing should apply the first character immediately"
    let preview = controls |> List.find(fun c -> c :? PictureBox) :?> PictureBox
    use sample = new Bitmap(preview.Width,preview.Height)
    preview.DrawToBitmap(sample,preview.ClientRectangle)
    check (seq {for x in 0..sample.Width-1 do for y in 0..sample.Height-1 do yield sample.GetPixel(x,y)}
           |> Seq.exists(fun pixel -> TextContrast.ratio pixel preview.BackColor >= 3.0)) "Text icon preview lost contrast"
    tiles.Head.PerformClick()
    check (editor.Text="" && choices.Count=6 && choices.[5]=favorites.[0]) "Picking from the grid retained the previous text icon"
    editor.Text <- "工作"
    check (choices.Count=7 && choices.[6]="工") "Re-entering the same text after a grid pick did not apply it"
    setPickerIcon (Some(EmojiChoice.prefix+EmojiChoice.favorites.[0]))
    activeTab <- IntPtr(102)
    switched.Trigger()
    Application.DoEvents()
    check (editor.Text="" && hasSelection EmojiChoice.favorites.[0]) "Switching tabs did not synchronize the selection"
    setPickerIcon None
    let closeButton = picker.AcceptButton :?> Control
    check (closeButton.Text=tr Strings.TabMenu.close) "The picker needs a Close button"
    check (closeButton.PointToScreen(Point.Empty).Y > editor.PointToScreen(Point(0,editor.Height)).Y) "Close must sit below the icon input"
    picker.AcceptButton.PerformClick()
    check (not picker.Visible && choices.Count=7) "Close should only close the icon picker"
    opening.Restart()
    (EmojiPicker() :> IEmojiPicker).Choose(host,choices.Add,None)
    printfn "METRIC emoji-reopen=%dms" opening.ElapsedMilliseconds
    use reopened = Application.OpenForms |> Seq.cast<Form> |> Seq.find(fun f -> f.Visible && f.Text=tr Strings.TabMenu.setTaskbarIcon)
    let loaded = descendants reopened |> Seq.filter(function :? Button as b -> Array.contains b.AccessibleName favorites && not (isNull b.Image) | _ -> false)
    check (Seq.length loaded=100) "Reopening the picker should reuse the rendered sheet immediately"
    reopened.Close()
    host.Controls.Remove input
    host.Close()

let checkSharedThreadPlacement() =
    // Two documents share a message pump. A blocked placement must keep the
    // second one pending without tying up the worker for a different application.
    use entered = new ManualResetEventSlim(false)
    use resume = new ManualResetEventSlim(false)
    use independent = new ManualResetEventSlim(false)
    let applied = Collections.Concurrent.ConcurrentQueue<int>()
    let queue = WindowPlacementQueue<int*int>((fun _ (_,value) valid ->
        if value=1 then
            entered.Set()
            resume.Wait()
            // A slow handler exhausts the batch so the next document needs a wake-up.
            Thread.Sleep(30)
        if valid() then applied.Enqueue(value)
        if value=4 then independent.Set()),workerLimit=2,threadOf=fst)
    let owner,other = obj(),obj()
    let first,second,third,different = IntPtr(1),IntPtr(2),IntPtr(3),IntPtr(4)
    for hwnd in [first;second;third;different] do queue.claim(owner,hwnd)
    try
        queue.submit(owner,first,(10,1))
        check (entered.Wait(10000)) "Shared-thread placement did not start"
        queue.submit(owner,second,(10,2))
        queue.submit(owner,third,(10,3))
        queue.submit(owner,different,(11,4))
        check (independent.Wait(10000)) "A busy UI thread blocked an unrelated application"
        check (applied.ToArray()=[|4|]) "Two native placements reached the same UI thread together"
        queue.submit(owner,second,(10,5))
        queue.mapPending(owner,second,fun (tid,n) -> Some(tid,n+1))
        queue.cancel(owner,third)
        queue.claim(other,first)
        queue.submit(other,first,(10,7))
        check (not(queue.isIdle owner) && not(queue.isIdle other)) "Waiting documents looked idle during transfer"
        resume.Set()
        pumpUntil(fun () -> queue.isIdle owner && queue.isIdle other)
        check (applied.ToArray()=[|4;6;7|]) "Shared-thread placements lost their order or applied stale geometry"
        queue.release(other,first)
        for hwnd in [second;third;different] do queue.release(owner,hwnd)
        check (queue.retainedCount=0) "The queue retained a released document"
    finally resume.Set()

let main() =
    // A pointer over a strip joins; over a group's window or a helper window owned by its
    // strip it previews a pane; anywhere else it floats.
    let strip =
        {new IDragDropTarget with
            member _.dragBegin() = ()
            member _.dragEnd() = ()
            member _.dragEnter _ _ = true
            member _.dragMove _ = ()
            member _.dragExit() = ()
            member _.takes pt = pt.x<100
            member _.dragCancel _ = ()}
    let surface = {new ILayoutDropTarget with
                    member _.probe(_,_,_) = Aimed(SplitAim,None,true)
                    member _.clearPreview() = ()
                    member _.commit(_,_) = true}
    let strips = Map2(List2([IntPtr 1,strip]))
    let surfaces = Map2(List2([IntPtr 1,surface;IntPtr 2,surface]))
    // The stub strip takes a tab left of x=100: near its tabs.
    let near,far = Pt(10,10),Pt(500,10)
    check (DragRouting.resolve strips surfaces near (IntPtr 1) IntPtr.Zero=StripHit(IntPtr 1)) "The strip itself did not join the dragged tab"
    // Over the strip's window away from its tabs, which runs the group's whole width, the tab is
    // over the group's window, not joining it.
    check (DragRouting.resolve strips surfaces far (IntPtr 1) IntPtr.Zero=LayoutHit(IntPtr 1)) "A strip took a tab far from its tabs"
    check (DragRouting.resolve strips surfaces near (IntPtr 2) IntPtr.Zero=LayoutHit(IntPtr 2)) "A group window did not offer a pane"
    check (DragRouting.resolve strips surfaces near (IntPtr 9) (IntPtr 1)=LayoutHit(IntPtr 1)) "A helper window owned by the strip did not offer its group's panes"
    check (DragRouting.resolve strips surfaces near (IntPtr 9) (IntPtr 8)=FreeHit) "An unrelated window took the drag"
    check (DragRouting.resolve strips surfaces near IntPtr.Zero IntPtr.Zero=FreeHit) "The desktop took the drag"
    // A tab held in one strip goes to another group's strip in sight under the pointer, though
    // still within the first strip's width: strips at the top of the screen lie over one another,
    // and the first one crossed kept the tab, which then joined a group out of sight.
    do
        let twoStrips = Map2(List2([IntPtr 1,strip;IntPtr 3,strip]))
        check (DragRouting.movesToStrip twoStrips near (IntPtr 1) (IntPtr 3)) "A tab held in one strip did not move to another group's strip under the pointer"
        check (not(DragRouting.movesToStrip twoStrips far (IntPtr 1) (IntPtr 3))) "A tab moved to another strip far from its tabs"
        check (not(DragRouting.movesToStrip twoStrips near (IntPtr 1) (IntPtr 1))) "A tab left the strip it is in"
        check (not(DragRouting.movesToStrip twoStrips near (IntPtr 1) (IntPtr 9))) "A tab left its strip for a window that is no strip"
        check (not(DragRouting.movesToStrip twoStrips near (IntPtr 1) IntPtr.Zero)) "A tab left its strip for nothing"
    // A split is offered once the pointer rests in a drop zone, not as it passes: let go on the
    // way, the tab comes out as a window of its own. An empty pane takes a drop at once.
    // The rest is time with the pointer stopped in one zone: a tremor of a few pixels keeps it, a
    // pointer still on its way, however slowly, starts it again.
    do
        let w,v = IntPtr 2,IntPtr 3
        let rest,radius = LayoutDwell.restMs,LayoutDwell.restRadius
        let left,below = SplitAt([],SideBySide,First),SplitAt([],Stacked,Second)
        let at = Pt(100,300)
        let step now key aim zone pt state = LayoutDwell.step now key aim zone pt radius rest state
        let s0,shown0 = step 0L w SplitAim (Some left) at None
        check (not shown0) "A split was offered as soon as the pointer reached a drop zone"
        check (LayoutDwell.progress (rest/2L) w left at radius rest s0=0.5) "The rest did not count the time the pointer stayed"
        let s1,shown1 = step (rest-1L) w SplitAim (Some left) (Pt(104,297)) s0
        check (not shown1) "A split was offered before the pointer had rested"
        let s2,shown2 = step rest w SplitAim (Some left) (Pt(97,306)) s1
        check shown2 "A pointer resting in a drop zone, trembling a few pixels, was not offered the split"
        let drifted,drifting = step rest w SplitAim (Some left) (Pt(100,300+radius+1)) s0
        check (not drifting && LayoutDwell.progress rest w left (Pt(100,300+radius+1)) radius rest drifted=0.0)
            "A pointer moving on slowly along an edge was offered the split, as if it had stopped"
        let _,shown3 = step (rest+10L) w SplitAim (Some below) (Pt(300,600)) s2
        check shown3 "Once offered, the split did not follow the pointer over the same window"
        check (LayoutDwell.progress (rest+10L) w below (Pt(300,600)) radius rest s2=1.0) "Once offered, another zone of the window rested again"
        let crossed,moving = step rest w SplitAim (Some below) at s0
        check (not moving && LayoutDwell.progress rest w below at radius rest crossed=0.0) "Crossing into another zone kept the rest"
        let _,other = step (rest*3L) v SplitAim (Some left) at s2
        check (not other) "Another window's split was offered without resting over it"
        let gone,shownGone = step (rest+20L) w NoAim None at s2
        check (gone.IsNone && not shownGone) "Leaving the drop zones kept the split offered"
        let _,again = step (rest+30L) w SplitAim (Some left) at gone
        check (not again) "Coming back into a drop zone offered the split without resting again"
        check (snd (step 0L w FillAim None at None)) "An empty pane did not take the drop at once"
        // A drop splits only once the place has grown in full; a flick away takes the offer back.
        let arm = LayoutDwell.armMs
        check (not(LayoutDwell.armed (rest+arm-1L) s2)) "Letting go while the place was still growing split the window"
        check (LayoutDwell.armed (rest+arm) s2) "A drop once the place had grown did not split"
        check (not(LayoutDwell.armed (rest*3L) s1)) "A drop before the rest was over split the window"
        check (LayoutDwell.armed 0L None) "An empty pane did not take the drop at once"
        check (PreviewGrow.durationMs=float arm) "The place took longer to grow than a split to arm"
        check (LayoutDwell.fling (LayoutDwell.flingSpeed+0.1) s2).IsNone "A flick away kept the split offered"
        check (LayoutDwell.fling (LayoutDwell.flingSpeed-0.1) s2=s2) "Moving on over the window took the offered split back"
        check (LayoutDwell.fling 10.0 s1=s1) "A fast move during the rest was taken for a flick"
        // After a flick away, the same window rests longer before offering the split again; others do not.
        let longer = LayoutDwell.restFor (Some w) w
        check (longer>rest && LayoutDwell.restFor (Some w) v=rest && LayoutDwell.restFor None w=rest)
            "The rest after a flick away did not wait longer over that window alone"
        let f0,_ = LayoutDwell.step 0L w SplitAim (Some left) at radius longer None
        check (not(snd(LayoutDwell.step rest w SplitAim (Some left) at radius longer f0))) "The window flung away from offered the split again after the usual rest"
        check (snd(LayoutDwell.step longer w SplitAim (Some left) at radius longer f0)) "The window flung away from never offered the split again"
        // The place grows out of the edge it takes, as Windows' snap preview does.
        let strip half axis side = SplitGeometry.edgeStrip half axis side 4
        let half = Rect(Pt(100,50),Sz(400,600))
        check (strip half SideBySide First=Rect(Pt(100,50),Sz(4,600)) && strip half Stacked Second=Rect(Pt(100,646),Sz(400,4)))
            "A split's place did not start inside the half, along the edge it takes"
        let from = strip half SideBySide Second
        check (PreviewGrow.between from half 0.0=from && PreviewGrow.between from half 1.0=half)
            "A split's place did not grow from its edge to the whole half"
        let midway = PreviewGrow.between from half 0.5
        check (midway.right=half.right && midway.left>half.left && midway.left<from.left)
            "A split's place did not grow from the edge it takes, held there"
    // The pointer over an app's child window, a browser's page say, is over the group's window.
    do
        use app = new Form(Text="Routing app",ShowInTaskbar=false,TopMost=true,StartPosition=FormStartPosition.Manual,
                           FormBorderStyle=FormBorderStyle.None,Location=Point(120,120),Size=Size(320,240))
        use page = new Panel(Dock=DockStyle.Fill)
        app.Controls.Add(page)
        app.Show()
        for _ in 1..5 do Application.DoEvents()
        let centre = Pt(280,240)
        check (WinUserApi.WindowFromPoint(centre.POINT)=page.Handle) "The routing fixture's child window is not under the pointer"
        let hit,owner = DragRouting.windowsAt centre
        check (hit=app.Handle) (sprintf "A drag over an app's child window found %A, not its window %A" hit app.Handle)
        let appSurfaces = Map2(List2([app.Handle,surface]))
        check (DragRouting.resolve strips appSurfaces centre hit owner=LayoutHit app.Handle) "A drag over an app's child window did not offer a pane"
        // A different window has focus. Only a window covering this point can block the drop.
        use cover = new Form(ShowInTaskbar=false,TopMost=true,StartPosition=FormStartPosition.Manual,
                             FormBorderStyle=FormBorderStyle.None,Location=Point(530,120),Size=Size(200,160))
        cover.Show()
        cover.Activate()
        Application.DoEvents()
        check (DragRouting.exposedAt centre appSurfaces=Some app.Handle) "An inactive exposed window was not a drop target"
        cover.Location <- Point(200,200)
        Application.DoEvents()
        check ((DragRouting.exposedAt centre appSurfaces).IsNone) "A covered window was offered for a split"
        // The pointer stops before the covering window leaves. No second mouse move
        // arrives, and the other screen keeps focus throughout the dwell.
        let edge = Pt(app.Right-2,app.Top+app.Height/2)
        cover.Location <- Point(edge.x-50,edge.y-40)
        Application.DoEvents()
        let offered = ref false
        let inactive =
            {new ILayoutDropTarget with
                member _.probe(_,pt,rest) =
                    let zone = SplitAt([],SideBySide,Second)
                    offered.Value <- pt=edge && rest zone>=1.0
                    Aimed(SplitAim,Some zone,offered.Value)
                member _.clearPreview() = ()
                member _.commit(_,_) = false}
        let carried = AnimationWindow(OS())
        let waiting =
            DragFloatingState({ imageOffset=(fun () -> Pt()); targets=Map2(); layoutTargets=Map2(List2([app.Handle,inactive]))
                                data=null; animationWindow=carried; onDragIn=ignore }) :> IDragState
        try
            check (fst (DragRouting.windowsAt edge)=cover.Handle) "The drag fixture did not start over the covering window"
            waiting.mouseMove edge
            let other = Mon.all.list |> List.tryFind(fun mon -> not(mon.displayRect.containsPoint edge))
            cover.Location <- other |> Option.map(fun mon -> Point(mon.workRect.x+40,mon.workRect.y+40)) |> Option.defaultValue (Point(530,120))
            let foreground = WinUserApi.GetForegroundWindow()
            let clock = Stopwatch.StartNew()
            while not offered.Value && clock.ElapsedMilliseconds<2000L do
                Application.DoEvents()
                Thread.Sleep(5)
            check (offered.Value && WinUserApi.GetForegroundWindow()=foreground && foreground<>app.Handle)
                  "An exposed edge needed focus or another mouse move to offer a split"
        finally
            waiting.dispose()
            carried.Dispose()
        cover.Hide()
        // A group showing only its rest line, no place yet, is told to take it away when the tab
        // floats off or the drag ends: the line once stayed on the screen after the drag.
        let cleared = ref 0
        let resting =
            {new ILayoutDropTarget with
                member _.probe(_,_,_) = Aimed(SplitAim,Some(SplitAt([],SideBySide,First)),false)
                member _.clearPreview() = cleared.Value <- cleared.Value+1
                member _.commit(_,_) = false}
        let animation = AnimationWindow(OS())
        try
            let floating =
                DragFloatingState({ imageOffset=(fun () -> Pt(0,0)); targets=Map2(); layoutTargets=Map2(List2([app.Handle,resting]))
                                    data=null; animationWindow=animation; onDragIn=ignore }) :> IDragState
            floating.mouseMove centre
            let away = Pt(app.Left+app.Width+400,app.Top+app.Height+300)
            check (fst (DragRouting.windowsAt away)<>app.Handle) "The routing fixture covers the point meant to be away from it"
            floating.mouseMove away
            check (cleared.Value=1) (sprintf "A tab floating off a window left its rest line: cleared %d times" cleared.Value)
            floating.mouseMove centre
            floating.dispose()
            check (cleared.Value=2) (sprintf "A drag ending over a window left its rest line: cleared %d times" cleared.Value)
        finally animation.Dispose()
    // A tab dragged from its strip, as the drag's capture window sees the pointer: it starts once
    // the pointer has moved, moves in its strip, goes over to another strip, floats away from any,
    // lands or is cancelled back to its strip.
    do
        let events = ResizeArray<string>()
        // Whether the source strip says it still takes a tab that left its own window.
        let sourceHolds = ref false
        // Each strip's window, set once shown: a strip takes a tab near its tabs, the first 200
        // pixels of its window here, within 24 of it above and below.
        let windows = Collections.Generic.Dictionary<string,Rectangle>()
        let stripTarget name =
            {new IDragDropTarget with
                member _.dragBegin() = events.Add(name+" begin")
                member _.dragEnd() = events.Add(name+" end")
                member _.dragEnter _ _ = events.Add(name+" enter"); true
                member _.dragMove _ = if not(events.Contains(name+" move")) then events.Add(name+" move")
                member _.dragExit() = events.Add(name+" exit")
                member _.takes pt =
                    (let r = windows.[name] in pt.x>=r.Left && pt.x<r.Left+200 && pt.y>=r.Top-24 && pt.y<r.Bottom+24)
                    || (name="source" && sourceHolds.Value)
                member _.dragCancel _ = events.Add(name+" cancel")}
        let parent =
            {new IDragDropParent with
                member _.dragBegin() = events.Add("parent begin")
                member _.dragDrop((_,data)) = events.Add("parent drop "+string data)
                member _.dragEnd stayedInStrip = events.Add(if stayedInStrip then "reordered" else "parent end")}
        let stripAt x = new Form(ShowInTaskbar=false,TopMost=true,StartPosition=FormStartPosition.Manual,
                                 FormBorderStyle=FormBorderStyle.None,Location=Point(x,600),Size=Size(300,30))
        use source = stripAt 120
        use other = stripAt 600
        source.Show(); other.Show()
        for _ in 1..5 do Application.DoEvents()
        windows.["source"] <- source.Bounds
        windows.["other"] <- other.Bounds
        let controller = DragDropController(parent,fun () -> true)
        let api = controller :> IDragDrop
        api.registerTarget(source.Handle,stripTarget "source")
        api.registerTarget(other.Handle,stripTarget "other")
        let start = Pt(200,615)
        let startDrag data =
            events.Clear()
            api.beginDrag(source.Handle,(fun _ -> failwith "no drag image here"),Pt(),start,box data,(fun () -> events.Add "clicked"))
            let capture = WinUserApi.GetCapture()
            check (capture<>IntPtr.Zero) "A drag began without taking the mouse capture"
            capture
        let send capture msg (pt:Pt) =
            let client = OS().windowFromHwnd(capture).ptToClient(pt)
            WinUserApi.SendMessage(capture,msg,IntPtr.Zero,IntPtr((client.y <<< 16) ||| (client.x &&& 0xFFFF))) |> ignore
        let move capture pt = send capture WindowMessages.WM_MOUSEMOVE pt
        let release capture pt = send capture WindowMessages.WM_LBUTTONUP pt
        let ended() = WinUserApi.GetCapture()=IntPtr.Zero && not(api.cancelDrag())
        let empty = Pt(950,300)
        check (WinUserApi.WindowFromPoint(Pt(750,615).POINT)=other.Handle && WinUserApi.WindowFromPoint(empty.POINT)<>source.Handle &&
               WinUserApi.WindowFromPoint(empty.POINT)<>other.Handle) "The drag fixture's strips are not where the pointer goes"
        // A click: the button comes up before the pointer moved, so no drag began.
        let capture = startDrag "click"
        move capture (Pt(202,616))
        release capture (Pt(202,616))
        // The click is told as one: the tab is chosen then, not as it is pressed.
        check (List.ofSeq events=["clicked"] && ended()) (sprintf "A click on a tab began a drag, or was not told as a click: %A" (List.ofSeq events))
        let capture = startDrag "reorder"
        move capture (Pt(230,615))
        move capture (Pt(260,615))
        release capture (Pt(260,615))
        check (events.Contains "reordered" && ended()) "Reordering in the source strip asked for a full scan"
        let capture = startDrag "return"
        move capture (Pt(230,615))
        move capture (Pt(750,615))
        move capture (Pt(230,615))
        release capture (Pt(230,615))
        check (events.Contains "other enter" && events.Contains "other exit" && events.Contains "parent end" && ended())
              "A tab that left and returned to its strip skipped membership checks"
        // Moved past the threshold, the tab is dragged in its strip, joins the other strip and lands there.
        let capture = startDrag "join"
        move capture (Pt(230,615))
        check (List.ofSeq events=["source begin";"other begin";"parent begin";"source enter"] || List.ofSeq events=["other begin";"source begin";"parent begin";"source enter"])
              (sprintf "A drag did not begin in its own strip: %A" (List.ofSeq events))
        move capture (Pt(260,615))
        check (events.Contains "source move") "A tab dragged in its strip did not move there"
        move capture (Pt(750,615))
        check (events.Contains "source exit" && events.Contains "other enter") (sprintf "A tab dragged over another strip did not go to it: %A" (List.ofSeq events))
        release capture (Pt(750,615))
        check (events.Contains "parent end" && events.Contains "source end" && events.Contains "other end" && not(events.Exists(fun e -> e.StartsWith "parent drop")) && ended())
              (sprintf "A tab let go over a strip did not end the drag there: %A" (List.ofSeq events))
        // No second move follows a jump to the other monitor's strip.
        source.Activate()
        let capture = startDrag "jump"
        move capture (Pt(750,615))
        release capture (Pt(750,615))
        check (events.Contains "other enter" && ended()) "A jump to the other strip needed another mouse move"
        // Dragged away from every strip, it floats and is let go as a window of its own.
        let capture = startDrag "float"
        move capture (Pt(230,615))
        move capture empty
        check (events.Contains "source exit") "A tab dragged away from its strip stayed in it"
        release capture empty
        check (events.Contains "parent drop float" && events.Contains "parent end" && ended()) (sprintf "A tab let go away from the strips was not dropped: %A" (List.ofSeq events))
        check (not(events.Contains "clicked")) "A dragged tab was told as clicked, and chosen, bringing its group up"
        // Over another strip's window far from its tabs, as over a title bar the strip runs along,
        // the tab is not taken in; near its tabs it is.
        let capture = startDrag "far"
        move capture (Pt(230,615))
        move capture (Pt(880,615))
        check (events.Contains "source exit" && not(events.Contains "other enter")) (sprintf "A strip took a tab far from its tabs: %A" (List.ofSeq events))
        move capture (Pt(750,615))
        check (events.Contains "other enter") (sprintf "A strip did not take a tab near its tabs: %A" (List.ofSeq events))
        release capture (Pt(750,615))
        check (ended()) "A drag taken in near a strip's tabs did not end"
        // Past its strip's own window but where the strip still takes it, the tab stays in, as far
        // out as it is taken in; it came out and went back in there on every move.
        let capture = startDrag "held"
        move capture (Pt(230,615))
        sourceHolds.Value <- true
        move capture (Pt(230,700))
        check (not(events.Contains "source exit")) (sprintf "A tab its strip still held came out of it: %A" (List.ofSeq events))
        sourceHolds.Value <- false
        move capture (Pt(230,702))
        check (events.Contains "source exit") "A tab its strip no longer held stayed in it"
        release capture (Pt(230,702))
        check (ended()) "A drag held by its strip did not end"
        // Cancelled while floating, as Escape does, it goes back to its strip.
        let capture = startDrag "cancel"
        move capture (Pt(230,615))
        move capture empty
        check (api.cancelDrag()) "A floating drag could not be cancelled"
        for _ in 1..5 do Application.DoEvents()
        check (events.Contains "source cancel" && events.Contains "parent end" && not(events.Exists(fun e -> e.StartsWith "parent drop")) && ended())
              (sprintf "A cancelled drag did not go back to its strip: %A" (List.ofSeq events))
        // Cancelled before it began, nothing happened to drag back.
        let _ = startDrag "early"
        check (api.cancelDrag()) "A drag about to begin could not be cancelled"
        for _ in 1..5 do Application.DoEvents()
        check (events.Count=0 && ended()) (sprintf "Cancelling a drag before it began did something: %A" (List.ofSeq events))
        // One drag at a time: a second press while one is on is not another drag.
        let capture = startDrag "first"
        api.beginDrag(other.Handle,(fun _ -> failwith "no drag image here"),Pt(),Pt(700,615),box "second",ignore)
        move capture (Pt(230,615))
        check (events.Contains "source enter" && not(events.Contains "other enter")) "A second drag took over the one already on"
        release capture (Pt(230,615))
        check (ended()) "Two drags at once left one open"
    // Lasts until the test process exits.
    Timer.timeBeginPeriod 1u |> ignore
    checkSharedThreadPlacement()
    // Hold a native-like call in flight, then replace its queued successors and
    // transfer the HWND. The old owner cannot publish its second phase or cancel
    // the new owner's work; removal also drops work that has not started.
    use entered = new ManualResetEventSlim(false)
    use resume = new ManualResetEventSlim(false)
    let applied = Collections.Concurrent.ConcurrentQueue<int>()
    let queue = WindowPlacementQueue<int>((fun _ value valid ->
        if value=1 then entered.Set(); resume.Wait()
        if valid() then applied.Enqueue(value)),workerLimit=1)
    let completed = Collections.Concurrent.ConcurrentQueue<obj>()
    use completion = queue.Idle.Subscribe(completed.Enqueue)
    let owner,other = obj(),obj()
    let first,removed = IntPtr(1),IntPtr(2)
    queue.claim(owner,first)
    queue.claim(owner,removed)
    try
        queue.submit(owner,first,1)
        check (entered.Wait(10000)) "Placement worker did not start"
        check (completed.IsEmpty) "An unfinished native call published completion"
        check (queue.isWindowBusyWith(owner,first,((=)1))) "In-flight request kind was lost"
        check (not(queue.isWindowBusyWith(owner,first,((=)99)))) "An unrelated request kind was marked busy"
        queue.submit(owner,first,2)
        queue.submit(owner,first,3)
        queue.submit(owner,removed,99)
        queue.release(owner,removed)
        check (queue.retainedCount=1) "Cancelled queued HWND remained retained behind a slow call"
        queue.claim(other,first)
        queue.mapPending(other,first,fun _ -> failwith "Selection revived the previous owner's in-flight placement")
        check (completed.ToArray()=[|owner|]) "Transferred work did not release the previous owner's wait"
        queue.submit(other,first,4)
        queue.release(owner,first)
        resume.Set()
        pumpUntil(fun () -> queue.isIdle(other) && queue.retainedCount=1 && completed.Count=2)
        check (completed.ToArray()=[|owner;other|]) "The replacement owner did not receive placement completion"
        check (applied.ToArray()=[|4|]) "Stale placement survived coalescing, transfer or removal"
        entered.Reset()
        resume.Reset()
        queue.submit(other,first,1)
        check (entered.Wait(10000)) "Second placement worker did not start"
        for value in 5..25 do queue.submit(other,first,value)
        check (completed.Count=2) "Pending requests repeatedly published completion"
        resume.Set()
        pumpUntil(fun () -> queue.isIdle(other) && completed.Count=3)
        check (applied.ToArray()=[|4;25|]) "Repeated placement requests did not retain only the latest state"
        queue.release(other,first)
        queue.release(other,first)
        check (completed.Count=3) "Releasing idle work published repeated completion"
        check (queue.retainedCount=0) "Placement queue retained a released HWND"
        completion.Dispose()
        queue.claim(other,first)
        queue.submit(other,first,26)
        pumpUntil(fun () -> queue.isIdle(other))
        check (completed.Count=3) "A disposed placement subscription received completion"
        entered.Reset()
        resume.Reset()
        queue.submit(other,first,1)
        check (entered.Wait(10000)) "Cancelled-placement worker did not start"
        queue.cancel(other,first)
        queue.mapPending(other,first,fun _ -> failwith "Selection revived a cancelled in-flight placement")
        resume.Set()
        pumpUntil(fun () -> queue.isIdle(other))
        check (applied.ToArray()=[|4;25;26|]) "Cancelled placement was applied again during selection"
        queue.release(other,first)
    finally resume.Set()
    // A window joining a maximized group opens at its own size. It is maximized where it is, never
    // first shown at the group's restore frame, and that frame follows once it is maximized.
    do
        use follower = new Form(Text="Joining follower",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,
                                Location=Point(80,80),Size=Size(300,200))
        let sizes = ResizeArray<Size>()
        follower.SizeChanged.Add(fun _ -> if follower.WindowState=FormWindowState.Normal then sizes.Add follower.Size)
        follower.Show()
        let window = OS().windowFromHwnd(follower.Handle)
        let restoreFrame = Rect(Pt(40,40),Sz(700,500))
        let maximized = { window.placement with showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED; rcNormalPosition=restoreFrame }
        let owner = obj()
        sizes.Clear()
        FollowerPlacement.queue.claim(owner,follower.Handle)
        FollowerPlacement.queue.submit(owner,follower.Handle,FollowerPlacement.request follower.Handle window.bounds maximized)
        pumpUntil(fun () -> FollowerPlacement.queue.isIdle(owner) && window.placement.showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED)
        FollowerPlacement.queue.release(owner,follower.Handle)
        check (sizes.Count=0) "A window joining a maximized group was first shown at the group's restore frame"
        check (window.placement.rcNormalPosition=restoreFrame) "A window maximized in place did not take the group's restore frame"
    let original = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","group-operations-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    try
        use settings = new Settings(true)
        let api = settings :> ISettings
        api.setValue("enableCtrlNumberHotKey",box false)
        api.setValue("autoHideMode",box "Never")
        let mouse = Event<int * IntPtr>()
        let newTabRequests = Collections.Concurrent.ConcurrentQueue<IntPtr>()
        let layouts = System.Collections.Concurrent.ConcurrentDictionary<IntPtr,TabIconLayout>()
        let mutable pickerIcon = None
        let mutable iconTarget = IntPtr.Zero
        let mutable renameKey = 0
        let names = Collections.Concurrent.ConcurrentDictionary<IntPtr,string>()
        let nameReads = ref 0
        /// The colour the program keeps for the group, as a group made by hand would.
        let groupColor = ref (None : TabColorChoice option)
        Services.register<IProgram>({new IProgram with
            member _.version = "test"
            member _.isFirstRun = false
            member _.refresh() = ()
            member _.regroupApplications _ = ()
            member _.shutdown() = ()
            member _.setWindowNameOverride((hwnd,name)) =
                match name with
                | Some name -> names.[hwnd] <- name
                | None -> names.TryRemove(hwnd) |> ignore
            member _.getWindowNameOverride hwnd =
                Threading.Interlocked.Increment(&nameReads.contents) |> ignore
                match names.TryGetValue(hwnd) with | true,name -> Some name | _ -> None
            member _.getTabIconLayout hwnd = layouts.GetOrAdd(hwnd,TabIconLayout.CustomMain)
            member _.setTabIconLayouts(windows,layout) = for hwnd in windows do layouts.[hwnd] <- layout
            member _.getTabIcon _ = pickerIcon
            member _.setTabIcons(windows,_) = iconTarget <- List.exactlyOne windows
            member _.getTabColorOverride _ = None
            member _.setTabColorOverrides _ = ()
            member _.getTabColor(_,_) = None
            member _.getTabColors(hwnds,_) = hwnds |> List.map(fun _ -> None)
            member _.getGroupColor _ = groupColor.Value
            member _.setGroupColor((_,color)) = groupColor.Value <- color
            member _.canKeepGroupColor _ = true
            member _.handMadeGroups() = []
            member _.ungroupHandMade _ = ()
            member _.groupIcon _ = None
            member _.setGroupIcon(_,_) = ()
            member _.appWindows = List2()
            member _.autoGroupingForApp _ = { selected=false; editable=true }
            member _.setAutoGroupingEnabled _ _ = ()
            member _.tabAppearanceInfo = ThemeService.currentAppearance()
            member _.setHotKey _ _ = true
            member self.tabMenuState path = TabMenuState.read self Services.filter path
            member _.getHotKey key =
                match key with
                | "newTab" -> 1614
                | "closeTab" -> SettingsCatalog.shortcutDefault "closeTab"
                | "rename-tab" -> renameKey
                | _ -> 0
            member _.newTab hwnd = newTabRequests.Enqueue(hwnd)
            member _.activateWindow _ = ()
            member _.suspendTabMonitoring() = ()
            member _.resumeTabMonitoring() = ()
            member _.llMouse = mouse.Publish
            member _.windowCandidates _ = []
            member _.switchGroupWindows _ = ()
            member _.toggleSearch _ = ()
            member _.saveGroupTemplate _ = ()
            member _.openGroupTemplate _ = ()
            member _.editGroupTemplate _ = ()
            member _.saveWorkspace() = ()
            member _.restoreWorkspace() = ()
            member _.restoreWorkspaceNamed _ = ()
            member _.moveTabTargets _ = []
            member _.detachTab _ = ()
            member _.editGroups _ = ()
            member _.windowShortcuts() = []
            member _.setWindowShortcut _ = true
            member _.customCommands() = []
            member _.saveCustomCommand _ = true
            member _.deleteCustomCommand _ = ()
            member _.groupShortcuts() = []
            member _.setGroupShortcut _ = true
            member _.shortcutHolder _ = None})
        Services.register<IFilterService>({new IFilterService with
            member _.isAppWindow _ = false
            member _.isAppWindowStyle _ = false
            member _.isTabbableWindow _ = false
            member _.isTabbingEnabledForAllProcessesByDefault with get()=false and set _=()
            member _.setIsTabbingEnabledForProcess _ _ = ()
            member _.setIsTabbingEnabledForProcesses _ _ = ()
            member _.getIsTabbingEnabledForProcess _ = false})
        let desktop = Desktop({new IDesktopNotification with
                                member _.dragDrop _ = ()
                                member _.dragEnd _ = ()},api,InvokerService.invoker :> IDispatcher)
        let info = (desktop :> IDesktop).createGroup(false) :?> GroupInfo
        let onGroup action =
            let mutable result = None
            info.invokeGroup(fun () -> result <- Some(try Choice1Of2(action info.group) with e -> Choice2Of2 e))
            pumpUntil(fun () -> result.IsSome)
            match result.Value with Choice1Of2 value -> value | Choice2Of2 error -> raise error
        let forms,handles,dispatcher = ThreadHelper.startOnThreadAndWait(fun () ->
            let forms = [for _ in 1..20 -> new HelperWindow()]
            forms,forms |> List.map(fun form -> form.Handle),InvokerService.invoker)
        let onHelper action =
            let mutable result = None
            dispatcher.asyncInvoke(fun () -> result <- Some(try Choice1Of2(action()) with error -> Choice2Of2 error))
            pumpUntil(fun () -> result.IsSome)
            match result.Value with Choice1Of2 value -> value | Choice2Of2 error -> raise error
        let flags = BindingFlags.Instance ||| BindingFlags.NonPublic
        let invoke name (group:WindowGroup) arguments =
            typeof<WindowGroup>.GetMethod(name,flags).Invoke(group,arguments)
        let groupTimer name (group:WindowGroup) =
            typeof<WindowGroup>.GetField(name,flags).GetValue(group) :?> System.Windows.Forms.Timer
        let transitionTimer = groupTimer "minimizeStateTimer"
        // Restore reconciliation can change z-order after the native workers finish.
        // Finish it before injecting placements that deliberately differ from the top window.
        let isOperationIdle (group:WindowGroup) = group.isPlacementIdle && not((transitionTimer group).Enabled)
        let waitOperation() = pumpUntil(fun () -> onGroup isOperationIdle)
        // Only the no-op placement probe counts every native positioning message,
        // including a delayed change to z-order from an earlier operation.
        let restoreChecks (group:WindowGroup) =
            typeof<WindowGroup>.GetField("restoreOrderTimers",flags).GetValue(group) :?> ResizeArray<System.Windows.Forms.Timer>
        let orderSettled group =
            isOperationIdle group && (restoreChecks group).Count=0 && not((groupTimer "nativeZorderTimer" group).Enabled)
        let waitForOrder() = pumpUntil(fun () -> onGroup orderSettled)
        let animationPreference = Win32Helper.GetMinMaxAnimation()
        let referenceOS = OS()
        onGroup(fun group ->
            for name in ["shellHookWindow";"winEventHandler"] do
                let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name=name)
                let cell = field.GetValue(group)
                let hook = cell.GetType().GetProperty("value").GetValue(cell) :?> IDisposable option
                hook |> Option.iter(fun subscription -> subscription.Dispose())
                cell.GetType().GetMethod("set").Invoke(cell,[|box (None:IDisposable option)|]) |> ignore)
        let benchmark = Environment.GetEnvironmentVariable("WINDOWTABS_GROUP_BENCHMARKS")="1"
        let preparedSamples name count prepare action =
            let wait() = waitOperation()
            onGroup prepare
            wait()
            onGroup(fun group -> action group 0)
            wait()
            // The warm-up and four repeats visit all five selection targets and both move directions.
            // Collect the longer timing distributions only for a benchmark run.
            let repeats = if benchmark then count else min 4 count
            let values = [for index in 1..repeats do
                            onGroup prepare
                            wait()
                            let value = onGroup(fun group ->
                                let clock = Stopwatch.StartNew()
                                action group index
                                clock.Elapsed.TotalMilliseconds)
                            wait()
                            yield value] |> List.sort
            if benchmark then
                printfn "PERF %s dispatch-median=%.3fms dispatch-p95=%.3fms" name values.[count/2] values.[min (count-1) (int(float count*0.95))]
        let samples name count action = preparedSamples name count ignore action
        try
            for count in [2;5;10;20] do
                for hwnd in handles |> List.take count do
                    if not((info :> IGroup).windows.contains ((=) hwnd)) then (info :> IGroup).addWindow(hwnd,false)
                pumpUntil(fun () -> onGroup(fun group -> group.windows.count=count))
                // A window New tab started lands beside the tab it was asked from, not at the end.
                if count=5 then
                    let order = onGroup(fun group -> group.lorder.list)
                    let added = List.last order
                    onGroup(fun group ->
                        let anchor = Tab order.Head
                        check (group.ts.editStack(StackSelected [anchor;Tab order.[2]])) "The new-tab fixture could not stack its anchors"
                        group.ts.setStackStyle(anchor,StackAccordion)
                        group.ts.toggleStack anchor
                        group.run(PlaceTabAfter(order.[1],order.Head))
                        check (group.ts.stackMembers anchor=[anchor;Tab order.[2]]) "Passive placement joined a manual stack")
                    (info :> IGroup).run(PlaceNewTabAfter(added,order.Head))
                    let placed = onGroup(fun group -> group.lorder.list)
                    check (placed=order.Head::added::(order.Tail |> List.filter((<>)added)))
                          (sprintf "New tab did not land after its tab: %A from %A" placed order)
                    onGroup(fun group ->
                        check (group.ts.stackMembers(Tab added)=[Tab order.Head;Tab added;Tab order.[2]] &&
                               group.ts.stackStyle(Tab added)=Some StackAccordion && group.ts.visibleTabs.Length=5)
                              "New tab did not inherit the anchor's open stack and local style"
                        group.ts.editStack(Unstack(Tab added)) |> ignore)
                    (info :> IGroup).run(PlaceTabAfter(added,order.[order.Length-2]))
                    check (onGroup(fun group -> group.lorder.list)=order) "A tab placed after the last one did not go back to the end"
                    // A window let go on the tabs by its own title bar takes the gap aimed at; a gap
                    // past the end is the end, and none goes ahead of a pinned tab. (Coming to the
                    // front is the activation every tab click goes through; these hidden helper
                    // windows do not come to the front reliably.)
                    let joined = order.[3]
                    let settle index = onGroup(fun group -> TitleBarJoin.settle group [joined] joined index)
                    let place() = onGroup(fun group -> group.lorder.list |> List.findIndex ((=) joined))
                    settle 1
                    check (place()=1) (sprintf "A title bar drop did not take the gap aimed at: at %d" (place()))
                    settle 99
                    check (place()=order.Length-1) (sprintf "A title bar drop past the last tab did not go to the end: at %d" (place()))
                    PinnedTabs.set order.Head true
                    try
                        settle 0
                        check (place()=1) (sprintf "A title bar drop went ahead of a pinned tab: at %d" (place()))
                    finally PinnedTabs.set order.Head false
                    onGroup(fun group -> group.ts.moveTab(Tab joined,3))
                    check (onGroup(fun group -> group.lorder.list)=order) "The tabs did not go back to their order after the title bar drops"
                    // A whole group let go on the tabs keeps its own order in the gap aimed at.
                    let whole = [order.[4];order.[3]]
                    onGroup(fun group -> TitleBarJoin.settle group whole order.[3] 1)
                    let landed = onGroup(fun group -> group.lorder.list)
                    check (landed=[order.[0];order.[4];order.[3];order.[1];order.[2]]) (sprintf "A group joining whole did not keep its order in the gap aimed at: %A from %A" landed order)
                    onGroup(fun group -> group.ts.moveTab(Tab order.[4],4); group.ts.moveTab(Tab order.[3],3))
                    check (onGroup(fun group -> group.lorder.list)=order) "The tabs did not go back to their order after a group joined whole"
                if count=2 then
                    waitOperation()
                    let source = onGroup(fun group -> group.topWindow)
                    onHelper(fun () -> for form in forms |> List.take 2 do form.Pinned <- false; form.Show())
                    onHelper(fun () -> OS().windowFromHwnd(source).move(Rect(Pt(60,60),Sz(900,600))))
                    pumpUntil(fun () -> onGroup(fun group -> group.placementBounds.width>=890 && group.isPlacementIdle))
                    // Moved by its title bar, the window keeps its tabs on it: they follow it, and
                    // the group's frame waits for the move's end. They were hidden for the move.
                    do
                        let event evt = onGroup(fun group -> invoke "handleWindowEvent" group [|box source;box evt|] |> ignore)
                        let position value dock unified =
                            api.setValue("tabPosition",box value)
                            pumpUntil(fun () -> onGroup(fun group -> group.ts.dock=dock && group.ts.isUnified=unified))
                            onGroup(fun group -> group.ts.bounds)
                        let edges = ["Left",TabDockLeft; "Right",TabDockRight; "Bottom",TabDockBottom]
                        let standard = edges |> List.map(fun (value,dock) -> position value dock false)
                        position "Horizontal" TabDockTop false |> ignore
                        api.setValue("tabBarMode",box "Unified")
                        pumpUntil(fun () -> onGroup(fun group -> group.ts.isUnified))
                        let top = onGroup(fun group -> group.ts.bounds)
                        List.iter2 (fun (value,dock) expected ->
                            let actual = position value dock false
                            check (actual=expected) (sprintf "Unified changed the %s strip from %A to %A" value expected actual)
                            check (position "Horizontal" TabDockTop true=top) (sprintf "Unified did not return after docking %s" value)
                        ) edges standard
                        let work = Mon.fromHwnd(source).Value.workRect
                        let show command =
                            onHelper(fun () -> OS().windowFromHwnd(source).showWindow(command))
                            event WinEvent.EVENT_OBJECT_LOCATIONCHANGE
                            waitOperation()
                        show ShowWindowCommands.SW_SHOWMAXIMIZED
                        pumpUntil(fun () -> onGroup(fun group -> group.isMaximized.value && group.ts.isShownInside.value))
                        check (onGroup(fun group -> group.ts.isUnified && group.ts.bounds.left=work.left &&
                                                       group.ts.bounds.right=work.right-Dpi.scale TabGeometry.captionButtonsReserve))
                              "Maximized tabs must leave the native caption buttons clear"
                        api.setValue("autoHideMode",box "Maximized")
                        pumpUntil(fun () -> onGroup(fun group -> group.ts.isShrunk && group.ts.bounds.width=work.width))
                        onGroup(fun group ->
                            let point = IntPtr((1 <<< 16) ||| (work.width/2))
                            WinUserApi.SendMessage(group.ts.hwnd,WindowMessages.WM_MOUSEMOVE,IntPtr.Zero,point) |> ignore)
                        pumpUntil(fun () -> onGroup(fun group -> not group.ts.isShrunk && group.ts.bounds.height>=group.tabAppearance.tabHeight))
                        check (onGroup(fun group -> group.ts.bounds.width=work.width)) "Hover did not reveal the full maximized row"
                        api.setValue("autoHideMode",box "Never")
                        pumpUntil(fun () -> onGroup(fun group -> group.ts.bounds.width<work.width))
                        show ShowWindowCommands.SW_SHOWNOACTIVATE
                        pumpUntil(fun () -> onGroup(fun group -> not group.isMaximized.value))
                        let restore = OS().windowFromHwnd(source).bounds
                        let moveTo bounds =
                            onHelper(fun () -> OS().windowFromHwnd(source).move(bounds))
                            event WinEvent.EVENT_OBJECT_LOCATIONCHANGE
                            waitOperation()
                        moveTo (Screen.FromHandle(source).Bounds.Rect)
                        pumpUntil(fun () -> onGroup(fun group -> not group.ts.visible && not (WinUserApi.IsWindowVisible group.ts.hwnd)))
                        moveTo restore
                        pumpUntil(fun () -> onGroup(fun group -> group.ts.visible && group.ts.isUnified && not group.ts.isShownInside.value))
                        let initialStrip = onGroup(fun group -> group.ts.bounds.location)
                        event WinEvent.EVENT_SYSTEM_MOVESIZESTART
                        check (onGroup(fun group -> group.bounds.value.IsSome)) "A window moved by its title bar hid its tabs"
                        check (onGroup(fun group -> group.isMoving.value)) "A window moved by its title bar was not marked moving, so its auto-hidden tabs stayed shrunk"
                        let before = onGroup(fun group -> group.placementBounds)
                        let frame name (group:WindowGroup) =
                            typeof<WindowGroup>.GetField(name,flags).GetValue(group) :?> GroupFrame option
                        onGroup(fun group ->
                            group.run(SetGroupBorder {GroupBorderStyle.Default with visibility=Some true;includeTabs=true})
                            let visible() = (OS().windowFromHwnd group.ts.hwnd).isVisible
                            let joined = (frame "groupFrame" group).Value
                            group.setMergePreview true
                            check (not (visible())) "Carried tabs overlapped the merge preview"
                            let plain = (frame "groupFrame" group).Value
                            check (not joined.Visible && plain.Visible) "The merge preview did not switch to the body outline"
                            group.setMergePreview false
                            check (visible() && joined.Visible && not plain.Visible) "Leaving the merge preview lost the carried tabs or outline"
                            let uploads = joined.bitmapUploads+plain.bitmapUploads
                            group.setMergePreview true
                            group.setMergePreview false
                            check (joined.bitmapUploads+plain.bitmapUploads=uploads) "Crossing the target again redrew a cached border")
                        let previewChanges = ref 0
                        use previewWatch = onGroup(fun group -> group.previewBoundsChanged.Subscribe(fun () -> previewChanges.Value <- previewChanges.Value+1))
                        onHelper(fun () -> let window = OS().windowFromHwnd(source) in window.move(window.bounds.move(30,20)))
                        let moved = OS().windowFromHwnd(source).visibleBounds
                        event WinEvent.EVENT_OBJECT_LOCATIONCHANGE
                        pumpUntil(fun () -> onGroup(fun group -> group.bounds.value=Some moved))
                        check (onGroup(fun group -> group.ts.bounds.location=initialStrip.add(Pt(30,20))))
                            "Unified must follow a native caption translation exactly once"
                        check (previewChanges.Value=0) "Moving the tab strip refreshed the taskbar previews during a title bar drag"
                        check (onGroup(fun group -> group.bounds.value=Some moved && group.placementBounds=before))
                            "The tabs of a window being moved did not follow it, or the group's frame moved before the move ended"
                        // A resize hides them as before: drawn again at every width, they held up each step.
                        onHelper(fun () -> let window = OS().windowFromHwnd(source) in window.move(Rect(window.bounds.location,Sz(window.bounds.width-40,window.bounds.height))))
                        event WinEvent.EVENT_OBJECT_LOCATIONCHANGE
                        pumpUntil(fun () -> onGroup(fun group -> group.bounds.value.IsNone))
                        check (onGroup(fun group -> group.bounds.value.IsNone)) "The tabs of a window being resized stayed on it"
                        event WinEvent.EVENT_SYSTEM_MOVESIZEEND
                        waitOperation()
                        onGroup(fun group ->
                            check ((frame "parkedFrame" group).IsNone) "A merge preview left its alternate outline behind"
                            group.run UseGlobalBorder)
                        api.setValue("tabBarMode",box "Standard")
                        pumpUntil(fun () -> onGroup(fun group -> not group.ts.isUnified))
                        check (previewChanges.Value>0) "The taskbar missed the settled frame after a title bar drag"
                        check (not(onGroup(fun group -> group.isMoving.value))) "A window let go stayed marked moving"
                        onHelper(fun () -> OS().windowFromHwnd(source).move(Rect(Pt(60,60),Sz(900,600))))
                        event WinEvent.EVENT_OBJECT_LOCATIONCHANGE
                        pumpUntil(fun () -> onGroup(fun group -> group.placementBounds.width>=890 && group.isPlacementIdle))
                        waitOperation()
                    let partner = handles |> List.take 2 |> List.find((<>) source)
                    // Last used tab goes back to the tab left by a click, which takes the new tab
                    // as active ahead of the foreground event, and from there returns.
                    do
                        let topIs hwnd = onGroup(fun group -> group.topWindow)=hwnd
                        let waitTop hwnd what =
                            let clock = Diagnostics.Stopwatch.StartNew()
                            while not (topIs hwnd) && clock.ElapsedMilliseconds<3000L do Application.DoEvents(); Threading.Thread.Sleep(20)
                            waitOperation()
                            check (topIs hwnd) (sprintf "%s: source %A partner %A top %A active %A target %A" what source partner (onGroup(fun group -> group.topWindow)) (onGroup(fun group -> group.activeTabs)) (onGroup(fun group -> group.lastUsedTab)))
                        onGroup(fun group -> group.tabActivate(Tab(partner),false))
                        waitTop partner "The partner did not come to the front for the last used tab check"
                        onGroup(fun group -> group.switchToLastActive false)
                        waitTop source "Last used tab did not go back to the tab left by a click"
                        onGroup(fun group -> group.switchToLastActive false)
                        waitTop partner "Last used tab did not return to the tab it came from"
                        onGroup(fun group -> group.switchToLastActive false)
                        waitTop source "Last used tab did not go back a second time"
                    let gap = Dpi.scale SplitMetrics.gap
                    let paneRect (group:WindowGroup) side = (SplitGeometry.paneRect gap group.layoutFrame group.splitLayout.Value [side]).Value
                    let pair first second axis focused = {tree={axis=axis;ratio=0.5;first=Leaf first;second=Leaf second};focused=[focused]}
                    let sides (group:WindowGroup) = let s = group.splitLayout.Value in s.tree.first,s.tree.second
                    let emptyPaneOf (group:WindowGroup) = group.emptyPaneHwnds |> List.tryHead |> Option.defaultValue IntPtr.Zero
                    let decoratorOf (group:WindowGroup) =
                        typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                        |> fun field -> field.GetValue(group.ts) :?> ILayoutDropTarget
                    let adjacent (group:WindowGroup) first second = group.lorder.list |> List.pairwise |> List.exists((=) (first,second))
                    onGroup(fun group -> group.execute(NewEmptyPane SideBySide))
                    waitOperation()
                    check (onGroup(fun group -> group.splitLayout=Some(pair (Occupied source) Empty SideBySide First))) "A tab could not open an empty pane beside itself"
                    // Owned by nothing, the empty pane is a drop surface of its own while it is there.
                    let emptyPane = onGroup emptyPaneOf
                    let surfaces = Services.get<IDragDrop>() :?> DragDropController
                    check (emptyPane<>IntPtr.Zero && surfaces.isLayoutTarget emptyPane) "A tab dragged over the empty pane found no drop surface"
                    onGroup(fun group -> group.tabActivate(Tab(partner),false))
                    waitOperation()
                    check (onGroup(fun group -> match group.layout with Parked s -> s.tree.second=Leaf Empty | _ -> false)) "Selecting an unrelated tab did not park the empty split"
                    check (OS().windowFromHwnd(partner).visibleBounds=onGroup(fun group -> group.layoutFrame)) "The unrelated tab did not fill the frame"
                    onGroup(fun group -> group.tabActivate(Tab(source),false))
                    waitOperation()
                    onGroup(fun group ->
                        group.execute(Swap None)
                        let s = group.splitLayout.Value
                        check (s.tree.first=Leaf Empty && s.tree.second=Leaf(Occupied source)) "Swapping lost the empty pane"
                        let a = paneRect group First
                        let point = Pt(a.x+a.width/2,a.y+a.height/2)
                        let decorator = decoratorOf group
                        let drag = box {sourceInFront=true; tab=Tab(partner);tabOffset=Pt();tabSize=Sz(100,24);layout=group.tabLayout }
                        check (previewed decorator (drag,point)) "The centre of an empty pane rejected a tab"
                        decorator.clearPreview()
                        check (group.splitLayout=Some s) "Cancelling an empty-pane preview changed the layout"
                        check (previewed decorator (drag,point)) "The empty pane could not be targeted again"
                        check (decorator.commit(drag,point)) "A previewed pane took no drop"
                        decorator.clearPreview()
                        check (sides group=(Leaf(Occupied partner),Leaf(Occupied source))) "Dropping did not fill the empty pane"
                        check (adjacent group partner source) "The pair's tabs did not end up next to each other")
                    waitOperation()
                    check (not(surfaces.isLayoutTarget emptyPane)) "A filled empty pane stayed a drop surface"
                    // A window that moved to another group is that group's drop surface: the old
                    // group's removal, which can run late, leaves the new registration alone.
                    do
                        let hwnd = IntPtr 0x7777
                        let later = {new ILayoutDropTarget with
                                        member _.probe(_,_,_) = Aimed(NoAim,None,false)
                                        member _.clearPreview() = ()
                                        member _.commit(_,_) = false}
                        let api = surfaces :> IDragDrop
                        api.registerLayoutTarget(hwnd,surface)
                        api.registerLayoutTarget(hwnd,later)
                        api.unregisterLayoutTarget(hwnd,surface)
                        check (surfaces.isLayoutTarget hwnd) "The old group's removal took the window's drop surface from its new group"
                        api.unregisterLayoutTarget(hwnd,later)
                        check (not(surfaces.isLayoutTarget hwnd)) "The new group's removal left the window a drop surface"
                        // A click released before its tab finished activating: the drag it began
                        // holds no capture to swallow the next click as its drop.
                        let clicked = ref false
                        api.beginDrag(source,(fun _ -> failwith "no drag image for a released click"),Pt(),Pt(),box "released",(fun () -> clicked.Value <- true))
                        check (WinUserApi.GetCapture()=IntPtr.Zero) "A drag begun after its button was released kept the mouse capture"
                        check (not(api.cancelDrag())) "A drag begun after its button was released stayed open"
                        check clicked.Value "A click released before its drag began was not told as a click"
                    check (onGroup(fun group -> group.ts.tabInfo(Tab(partner)).splitTrail=Some [SideBySide,First] && group.ts.tabInfo(Tab(source)).splitTrail=Some [SideBySide,Second])) "Pane tabs carry no badge"
                    check (onGroup(fun group -> group.ts.tabInfo(Tab(partner)).text=group.tabName partner)) "The badge leaked into the tab's name"
                    onGroup(fun group -> group.execute(EndSplit(Some source)))
                    waitOperation()
                    check (onGroup(fun group -> group.layout=GroupLayout.Single && group.ts.tabInfo(Tab(partner)).splitTrail=None)) "Ending the split kept a badge"
                    onGroup(fun group -> group.removeWindow(partner); group.execute(NewEmptyPane Stacked))
                    waitOperation()
                    check (onGroup(fun group -> group.windows.count=1 && group.splitLayout.Value.tree.second=Leaf Empty)) "A singleton could not create an empty pane"
                    // Esc beside the empty pane closes it, as its close button does.
                    onGroup(fun group -> group.closeEmptyPane())
                    waitOperation()
                    check (onGroup(fun group -> group.layout=GroupLayout.Single && group.emptyPaneHwnds.IsEmpty)) "Closing an empty pane left the split"
                    onGroup(fun group -> group.execute(NewEmptyPane Stacked))
                    waitOperation()
                    onGroup(fun group ->
                        group.addWindow(partner,false)
                        group.execute(FillPane(partner,[Second])))
                    waitOperation()
                    check (onGroup(fun group -> sides group=(Leaf(Occupied source),Leaf(Occupied partner)))) "A joining window did not fill the empty pane"
                    // Once filled, there is no empty pane for Esc to close.
                    onGroup(fun group -> group.closeEmptyPane())
                    check (onGroup(fun group -> group.splitLayout.Value.tree.second=Leaf(Occupied partner))) "Esc ended a split with no empty pane"
                    onGroup(fun group -> group.execute(EndSplit(Some source)))
                    waitOperation()
                    onGroup(fun group -> group.execute(SplitWith(partner,SideBySide)))
                    pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle && group.splitLayout.IsSome))
                    let waitSplit() =
                        let placed () = onGroup(fun group ->
                            match group.splitLayout with
                            | Some s ->
                                SplitView.windows s |> List.forall(fun hwnd ->
                                    OS().windowFromHwnd(hwnd).visibleBounds=(SplitGeometry.paneRect gap group.layoutFrame s (SplitView.pathOf hwnd s).Value).Value)
                            | None -> failwith "Split layout unexpectedly ended")
                        try pumpUntil placed
                        with _ ->
                            let report = onGroup(fun group ->
                                let s = group.splitLayout.Value
                                SplitView.windows s |> List.map(fun hwnd ->
                                    sprintf "%A actual=%A wanted=%A" hwnd (OS().windowFromHwnd(hwnd).visibleBounds) ((SplitGeometry.paneRect gap group.layoutFrame s (SplitView.pathOf hwnd s).Value).Value))
                                |> String.concat "; ")
                            failwithf "The panes did not reach their places: %s" report
                    waitSplit()
                    check (onGroup(fun group -> adjacent group source partner)) "Splitting did not bring the pair's tabs together"
                    // The divider's band is centred on the seam and covers both panes' invisible resize
                    // borders, so a press near the seam drags the divider and never a pane's own edge.
                    do
                        let divider = onGroup(fun group ->
                            let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="splitDividers")
                            snd (field.GetValue(group) :?> Map<PanePath,SplitDivider * IntPtr>).[[]])
                        let seam = (onGroup(fun group -> paneRect group First)).right
                        let band() = OS().windowFromHwnd(divider).bounds
                        pumpUntil(fun () -> (band()).width=Dpi.scale SplitMetrics.dividerGrab)
                        let border = Dpi.scale 6
                        check ((band()).left<=seam-border && (band()).right>=seam+border)
                              (sprintf "The divider's band %A leaves a pane's resize border bare at the seam %d" (band()) seam)
                    let firstFrame = onGroup(fun group -> group.layoutFrame)
                    onHelper(fun () -> OS().windowFromHwnd(source).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED))
                    pumpUntil(fun () -> onGroup(fun group -> group.isSplitFilled))
                    waitOperation()
                    waitSplit()
                    let filled = onGroup(fun group -> group.layoutFrame)
                    check (filled=Mon.fromHwnd(source).Value.workRect) "Native maximize did not fill the split work area"
                    onHelper(fun () -> OS().windowFromHwnd(source).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED))
                    pumpUntil(fun () -> onGroup(fun group -> not group.isSplitFilled))
                    waitOperation()
                    waitSplit()
                    check (onGroup(fun group -> group.layoutFrame=firstFrame)) "A second maximize did not restore the split size"
                    onGroup(fun group -> group.execute ToggleFill)
                    waitOperation()
                    waitSplit()
                    onGroup(fun group -> invoke "handleWindowEvent" group [|box source;box WinEvent.EVENT_SYSTEM_MOVESIZESTART|] |> ignore)
                    onHelper(fun () ->
                        let window = OS().windowFromHwnd(source)
                        window.move(window.bounds.move(12,48)))
                    pumpUntil(fun () -> onGroup(fun group -> group.layoutFrame=filled.move(12,48)))
                    onGroup(fun group -> invoke "handleWindowEvent" group [|box source;box WinEvent.EVENT_SYSTEM_MOVESIZEEND|] |> ignore)
                    waitOperation()
                    waitSplit()
                    check (onGroup(fun group -> group.layoutFrame=filled.move(12,48))) "Moving a work-area-sized split snapped it back to the top"
                    onGroup(fun group -> group.restoreLayout(group.layout,firstFrame))
                    waitOperation()
                    waitSplit()
                    onGroup(fun group -> invoke "handleWindowEvent" group [|box source;box WinEvent.EVENT_SYSTEM_MOVESIZESTART|] |> ignore)
                    onHelper(fun () ->
                        let window = OS().windowFromHwnd(source)
                        window.move(window.bounds.move(12,8)))
                    pumpUntil(fun () -> onGroup(fun group -> group.layoutFrame=firstFrame.move(12,8)))
                    onGroup(fun group -> invoke "handleWindowEvent" group [|box source;box WinEvent.EVENT_SYSTEM_MOVESIZEEND|] |> ignore)
                    waitSplit()
                    let movedFrame = onGroup(fun group -> group.layoutFrame)
                    // The command palette in front over the group leaves it the group in front: taken
                    // as gone to the back, its tabs dimmed, then came back step by step as it closed.
                    do
                        let overlay = IntPtr 0x5150
                        ForegroundOverlays.add overlay
                        try
                            let before = onGroup(fun group -> group.foreground)
                            onGroup(fun group -> invoke "handleWindowEvent" group [|box overlay;box WinEvent.EVENT_SYSTEM_FOREGROUND|] |> ignore)
                            check (onGroup(fun group -> group.foreground)=before) "The command palette in front took the group's foreground"
                        finally ForegroundOverlays.remove overlay
                    for hwnd in [source;partner;source] do
                        onGroup(fun group -> group.foreground <- hwnd)
                        waitSplit()
                        check ((onGroup(fun group -> group.layoutFrame))=movedFrame) "Selecting a pane changed the group frame"
                    onGroup(fun group -> group.execute(SetRatio([],0.6)))
                    waitSplit()
                    onGroup(fun group -> group.execute(Swap None))
                    waitSplit()
                    check ((onGroup(fun group -> group.splitLayout.Value.tree.first))=Leaf(Occupied partner)) "Swap did not exchange panes"
                    onGroup(fun group -> group.execute(SplitWith(partner,Stacked)))
                    waitSplit()
                    check ((onGroup(fun group -> group.splitLayout.Value.tree.axis))=Stacked) "Splitting with an existing pane did not change the axis"
                    let third = handles.[2]
                    onHelper(fun () -> forms.[2].Pinned <- false; forms.[2].Show())
                    onGroup(fun group -> group.addWindow(third,false))
                    waitSplit()
                    let beforeThird = onGroup(fun group -> group.splitLayout.Value)
                    // Parking the panes and bringing them back reads no tab again: their places
                    // are the same either way, and reading every tab held the strip back.
                    let readsBefore = nameReads.Value
                    onGroup(fun group -> group.tabActivate(Tab(third),false))
                    waitOperation()
                    check (onGroup(fun group -> group.layout=Parked beforeThird)) "Third tab replaced a split member"
                    check (OS().windowFromHwnd(third).visibleBounds=movedFrame) "Third tab did not occupy the whole group"
                    check (onGroup(fun group -> group.ts.zorder.head=Tab third)) "The strip did not show the tab chosen over the panes as the one in front"
                    onGroup(fun group -> group.tabActivate(Tab(SplitView.window [First] beforeThird |> Option.get),false))
                    waitSplit()
                    check (onGroup(fun group -> group.splitLayout=Some {beforeThird with focused=[First]})) "Returning to a split did not restore both panes and their ratio"
                    check (nameReads.Value=readsBefore) (sprintf "Parking the panes and bringing them back read the tabs again: %d reads" (nameReads.Value-readsBefore))
                    // A fourth tab chosen over the parked panes, then the third again, and the third
                    // dragged out: the fourth comes back, not the panes' focused window, which the
                    // park stacked just under the third as it did every other tab.
                    do
                        let fourth = handles.[3]
                        onHelper(fun () -> forms.[3].Pinned <- false; forms.[3].Show())
                        onGroup(fun group -> group.addWindow(fourth,false))
                        waitOperation()
                        onGroup(fun group -> group.tabActivate(Tab(fourth),false))
                        waitOperation()
                        onGroup(fun group -> group.tabActivate(Tab(third),false))
                        waitOperation()
                        check (onGroup(fun group -> group.topWindow=third && (match group.layout with Parked _ -> true | _ -> false))) "The third tab did not show over the parked panes"
                        onGroup(fun group ->
                            group.removeWindow third
                            OS().windowFromHwnd(third).hideOffScreen(None)
                            group.showTabBefore third)
                        waitOperation()
                        check (onGroup(fun group -> group.topWindow=fourth && (match group.layout with Parked _ -> true | _ -> false))) (sprintf "Dragging the shown tab out did not bring back the tab shown before it: top %A, fourth %A, layout %A" (onGroup(fun group -> group.topWindow)) fourth (onGroup(fun group -> group.layout)))
                        onGroup(fun group -> group.addWindow(third,false))
                        waitOperation()
                        onGroup(fun group -> group.removeWindow fourth)
                        waitOperation()
                        onHelper(fun () -> forms.[3].Hide(); forms.[3].Pinned <- true; forms.[3].Bounds <- Rectangle(-20000,-20000,640,480))
                        onGroup(fun group -> group.tabActivate(Tab(third),false))
                        waitOperation()
                    // Back and forth between a pane and the third tab, which waits pane-sized under
                    // the host pane while the split shows: shown again, it must fill the whole group.
                    for delay in [0;80] do
                        onHelper(fun () -> for form in forms |> List.take 3 do form.Delay <- delay)
                        try
                            for pane in [Second;First] do
                                onGroup(fun group -> group.tabActivate(Tab(SplitView.window [pane] beforeThird |> Option.get),false))
                                waitSplit()
                                onGroup(fun group -> group.tabActivate(Tab(third),false))
                                waitOperation()
                                let parked = onGroup(fun group -> group.layout)
                                check (parked=Parked {beforeThird with focused=[pane]}) (sprintf "Third tab shown again (delay %d) replaced a split member: %A" delay parked)
                                check (OS().windowFromHwnd(third).visibleBounds=movedFrame) (sprintf "Third tab shown again (delay %d) kept the pane size: %A instead of %A" delay (OS().windowFromHwnd(third).visibleBounds) movedFrame)
                                check ((onGroup(fun group -> group.layoutFrame))=movedFrame) (sprintf "Third tab shown again (delay %d) changed the group frame" delay)
                            // Switched before the panes have been placed, the third tab still fills the group.
                            onGroup(fun group -> group.tabActivate(Tab(SplitView.window [First] beforeThird |> Option.get),false))
                            onGroup(fun group -> group.tabActivate(Tab(third),false))
                            waitOperation()
                            check (OS().windowFromHwnd(third).visibleBounds=movedFrame) (sprintf "Third tab shown at once (delay %d) kept the pane size: %A instead of %A" delay (OS().windowFromHwnd(third).visibleBounds) movedFrame)
                        finally onHelper(fun () -> for form in forms |> List.take 3 do form.Delay <- 0)
                    onGroup(fun group -> group.tabActivate(Tab(SplitView.window [First] beforeThird |> Option.get),false))
                    waitSplit()
                    // Shown again while no worker can start its placement before the group has put
                    // it in front: that order change cancelled the placement, and the tab kept its
                    // pane's size whenever the worker lost the race.
                    withPoolHeld(fun () -> onGroup(fun group -> group.tabActivate(Tab(third),false)))
                    waitOperation()
                    check (OS().windowFromHwnd(third).visibleBounds=movedFrame) (sprintf "Third tab shown again with its placement delayed kept the pane size: %A instead of %A" (OS().windowFromHwnd(third).visibleBounds) movedFrame)
                    onGroup(fun group -> group.tabActivate(Tab(SplitView.window [First] beforeThird |> Option.get),false))
                    waitSplit()
                    onGroup(fun group -> group.minimizeAll())
                    pumpUntil(fun () -> handles |> List.take 3 |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMinimized))
                    waitOperation()
                    onGroup(fun group -> group.restoreAll())
                    waitOperation()
                    waitSplit()
                    onGroup(fun group -> group.removeWindow(third))
                    waitOperation()
                    check (onGroup(fun group -> group.splitLayout.IsSome && group.windows.count=2)) "Removing an unrelated tab ended the split"
                    onHelper(fun () -> forms.[2].Hide(); forms.[2].Pinned <- true; forms.[2].Bounds <- Rectangle(-20000,-20000,640,480))
                    onGroup(fun group ->
                        group.execute(ToggleAxis None)
                        group.execute(DropInto(partner,[],SideBySide,Second)))
                    waitSplit()
                    check (onGroup(fun group -> group.splitLayout.Value.tree.axis=SideBySide && group.splitLayout.Value.tree.second=Leaf(Occupied partner))) "Dropping a pane on the other side did not move it there"
                    onGroup(fun group ->
                        let decorator = decoratorOf group
                        let before = group.splitLayout.Value
                        let order = group.lorder.list
                        let drag = box {sourceInFront=true; tab=Tab(partner);tabOffset=Pt();tabSize=Sz(100,24);layout=group.tabLayout }
                        let frame = group.layoutFrame
                        let point = Pt(frame.left+2,frame.y+frame.height/2)
                        check (previewed decorator (drag,point)) "Own edge did not accept a split preview"
                        decorator.clearPreview()
                        check (group.splitLayout=Some before && group.lorder.list=order) "Cancelling a preview changed layout or membership"
                        check (previewed decorator (drag,point)) "Repeated split preview failed"
                        check (decorator.commit(drag,point)) "A previewed pane took no drop"
                        decorator.clearPreview()
                        check (group.splitLayout.Value.tree.first=Leaf(Occupied partner)) "Dragging a pane to the opposite edge did not swap it")
                    waitSplit()
                    waitOperation()
                    // The drop preview fades out rather than vanishing, and is gone once it has.
                    do
                        let previewShown () = onGroup(fun group ->
                            let decorator = decoratorOf group
                            let field = decorator.GetType().GetFields(flags) |> Array.find(fun field -> field.Name="layoutPreview")
                            match field.GetValue(decorator) with
                            | null -> false
                            | value -> (value.GetType().GetProperty("Value").GetValue(value) :?> Form).Visible)
                        onGroup(fun group ->
                            let drag = box {sourceInFront=true; tab=Tab(partner);tabOffset=Pt();tabSize=Sz(100,24);layout=group.tabLayout }
                            let frame = group.layoutFrame
                            check (previewed (decoratorOf group) (drag,Pt(frame.left+2,frame.y+frame.height/2))) "A drop preview did not show")
                        check (previewShown()) "A drop preview was not visible"
                        onGroup(fun group -> (decoratorOf group).clearPreview())
                        if SystemInformation.UIEffectsEnabled then check (previewShown()) "The drop preview vanished at once rather than fading out"
                        pumpUntil(fun () -> not(previewShown()))
                        check (not(previewShown())) "The drop preview stayed after its fade"
                    // A third tab dropped at a pane's edge splits that pane again: three panes at their
                    // rectangles, a divider per split, the tabs in layout order; closed, the pane gives
                    // its room back to its neighbour.
                    do
                        let dividers (group:WindowGroup) =
                            let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="splitDividers")
                            (field.GetValue(group) :?> Map<PanePath,SplitDivider * IntPtr>).Count
                        onHelper(fun () -> forms.[2].Pinned <- false; forms.[2].Show())
                        onGroup(fun group -> group.addWindow(third,false))
                        waitOperation()
                        let shown = onGroup(fun group -> group.topWindow)
                        onGroup(fun group -> group.dropTab(third,SplitAt([Second],Stacked,Second),shown))
                        waitSplit()
                        let s,order = onGroup(fun group -> group.splitLayout.Value,group.lorder.list)
                        check (SplitView.pathOf third s=Some [Second;Second] && List.length(SplitView.windows s)=3) (sprintf "The third tab did not take the lower half of the second pane: %A" s)
                        check (onGroup dividers=2) "A nested split did not get a divider of its own"
                        check (SplitView.windows s |> List.pairwise |> List.forall(fun (a,b) -> List.findIndex ((=) b) order=List.findIndex ((=) a) order+1)) (sprintf "The panes' tabs are not next to each other in layout order: %A" order)
                        let lower = OS().windowFromHwnd(third).visibleBounds
                        let upper = OS().windowFromHwnd((SplitView.window [Second;First] s).Value).visibleBounds
                        check (lower.top>upper.top && lower.x=upper.x && lower.width=upper.width) (sprintf "The nested panes are not one above the other: %A %A" upper lower)
                        onGroup(fun group -> group.execute(ClosePane(Some [Second;Second])))
                        waitSplit()
                        check (onGroup(fun group -> List.length(SplitView.windows group.splitLayout.Value)=2 && group.windows.count=3 && dividers group=1)) "Closing the nested pane did not give its room back"
                        // A tab behind, raised over the panes by its own app, goes back under all of
                        // them: a little larger than the pane it waits under, as an app on a character
                        // grid is, it showed at the seam over the other pane.
                        do
                            let panes = onGroup(fun group -> SplitView.windows group.splitLayout.Value)
                            let z hwnd = OS().windowFromHwnd(hwnd).zorder
                            let strip = onGroup(fun group -> group.ts.hwnd)
                            WinUserApi.SetWindowPos(third,strip,0,0,0,0,
                                SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
                            check (panes |> List.forall(fun pane -> z third < z pane)) "The test could not raise the tab behind over the panes"
                            pumpUntil(fun () -> panes |> List.forall(fun pane -> z third > z pane))
                            // The backdrop lies between: under every pane, over the tabs behind.
                            let backdrop = onGroup(fun group -> group.backdropHwnd)
                            check (backdrop<>IntPtr.Zero && WinUserApi.IsWindowVisible backdrop) "No backdrop behind the panes"
                            pumpUntil(fun () -> panes |> List.forall(fun pane -> z pane < z backdrop) && z backdrop < z third)
                            check (OS().windowFromHwnd(backdrop).bounds=onGroup(fun group -> group.layoutFrame)) "The backdrop does not cover the group's frame"
                        onGroup(fun group -> group.removeWindow(third))
                        waitOperation()
                        onHelper(fun () -> forms.[2].Hide(); forms.[2].Pinned <- true; forms.[2].Bounds <- Rectangle(-20000,-20000,640,480))
                    waitSplit()
                    // What the windows remember of their split comes back in another group, as after
                    // a restart: the panes, the ratio and the frame, once both windows have arrived.
                    do
                        let frameBefore,before = onGroup(fun group -> group.layoutFrame,group.splitLayout.Value)
                        onGroup(fun group -> group.execute(SetRatio([],0.6)))
                        waitSplit()
                        let shape = onGroup(fun group -> group.splitLayout.Value)
                        let saved = [source;partner] |> List.map(fun hwnd -> hwnd,WindowSplitLayout.read hwnd)
                        check (saved |> List.forall(fun (_,place) -> place |> Option.exists(fun (_,frame) -> frame=frameBefore))) (sprintf "The pane windows do not remember their split at its frame: %A" saved)
                        // Taken apart, which clears the windows, and put on them again as a restart finds them.
                        onGroup(fun group -> group.removeWindow source; group.removeWindow partner)
                        waitOperation()
                        for hwnd,place in saved do WindowSplitLayout.save hwnd (fst place.Value) (snd place.Value)
                        let again = (desktop :> IDesktop).createGroup(false) :?> GroupInfo
                        let onAgain action =
                            let mutable result = None
                            again.invokeGroup(fun () -> result <- Some(try Choice1Of2(action again.group) with e -> Choice2Of2 e))
                            pumpUntil(fun () -> result.IsSome)
                            match result.Value with Choice1Of2 value -> value | Choice2Of2 error -> raise error
                        try
                            onAgain(fun group -> group.addWindow(source,false))
                            check (onAgain(fun group -> group.layout=GroupLayout.Single)) "One window alone brought a split back"
                            onAgain(fun group -> group.addWindow(partner,false))
                            pumpUntil(fun () -> onAgain(fun group -> group.splitLayout=Some shape))
                            pumpUntil(fun () -> onAgain(fun group -> group.isPlacementIdle))
                            check (onAgain(fun group -> group.layoutFrame)=frameBefore) (sprintf "The split did not come back at its frame: %A instead of %A" (onAgain(fun group -> group.layoutFrame)) frameBefore)
                            for hwnd in [source;partner] do
                                let wanted = (SplitGeometry.paneRect gap frameBefore shape (SplitView.pathOf hwnd shape).Value).Value
                                check (OS().windowFromHwnd(hwnd).visibleBounds=wanted) (sprintf "A pane did not come back in place: %A instead of %A" (OS().windowFromHwnd(hwnd).visibleBounds) wanted)
                        finally
                            // Back to the group the rest of the suite uses, as it was.
                            onAgain(fun group -> group.removeWindow source; group.removeWindow partner)
                            (again :> IGroup).destroy()
                        onGroup(fun group -> group.addWindow(source,false); group.addWindow(partner,false))
                        waitOperation()
                        onGroup(fun group -> group.restoreLayout(Split before,frameBefore))
                        waitSplit()
                    // A pane its own app raises over the tabs, with no foreground change and no notice
                    // to the group, is put back under them.
                    do
                        let strip,top,panes = onGroup(fun group -> group.ts.hwnd,group.topWindow,SplitView.windows group.splitLayout.Value)
                        let raised = panes |> List.find((<>) top)
                        let z hwnd = OS().windowFromHwnd(hwnd).zorder
                        // Just over the tabs, as an app raising itself lands at the top.
                        let over = WinUserApi.GetWindow(strip,GetWindowConstants.GW_HWNDPREV)
                        let moved = WinUserApi.SetWindowPos(raised,over,0,0,0,0,
                                        SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE)
                        check (z raised < z strip) (sprintf "The test could not raise a pane over the tabs: moved %A, pane %d, strip %d, top %d, strip topmost %b, owner %A, raised %A"
                                                        moved (z raised) (z strip) (z top) (OS().windowFromHwnd(strip).isTopMost) (WinUserApi.GetWindow(strip,GetWindowConstants.GW_OWNER)) raised)
                        let clock = Stopwatch.StartNew()
                        pumpUntil(fun () -> panes |> List.forall(fun hwnd -> z strip < z hwnd))
                        printfn "METRIC raised-pane-covered-tabs=%dms" clock.ElapsedMilliseconds
                        let divider = onGroup(fun group ->
                            let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="splitDividers")
                            snd (field.GetValue(group) :?> Map<PanePath,SplitDivider * IntPtr>).[[]])
                        pumpUntil(fun () -> panes |> List.forall(fun hwnd -> z divider < z hwnd))
                        check (WinUserApi.SetWindowPos(raised,strip,0,0,0,0,
                                   SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE))
                              "Could not raise the pane beneath the strip"
                        pumpUntil(fun () -> panes |> List.forall(fun hwnd -> z divider < z hwnd))
                    // The pane in focus leads the group whichever pane its app or a click raised last:
                    // its tab shows in front and the strip belongs to it. Led by the other pane, the
                    // focus showed on the wrong tab and the focused app covered the tabs.
                    for side in [First;Second;First] do
                        onGroup(fun group -> group.execute(FocusPane [side]))
                        waitOperation()
                        let strip,focused,other = onGroup(fun group ->
                            let s = group.splitLayout.Value
                            group.ts.hwnd,(SplitView.window [side] s).Value,(SplitView.window [Side.other side] s).Value)
                        // The other pane, raised over both as its app may, without a foreground change.
                        let over = WinUserApi.GetWindow(strip,GetWindowConstants.GW_HWNDPREV)
                        WinUserApi.SetWindowPos(other,over,0,0,0,0,
                            SetWindowPosFlags.SWP_NOMOVE ||| SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
                        let z hwnd = OS().windowFromHwnd(hwnd).zorder
                        pumpUntil(fun () -> z strip < z focused && z strip < z other)
                        onGroup(fun group -> group.main(group.topWindow,WinEvent.EVENT_OBJECT_REORDER))
                        waitOperation()
                        let top,owner,shareable = onGroup(fun group -> group.topWindow,WinUserApi.GetWindow(group.ts.hwnd,GetWindowConstants.GW_OWNER),group.canShareInput focused)
                        check (top=focused && (owner=focused || not shareable))
                              (sprintf "The %A pane in focus does not lead the group: top %A, strip owner %A, focused %A" side top owner focused)
                    // The pair's tabs dragged into the other order swap the panes; a click after does
                    // not put the tabs back.
                    do
                        let first,second = onGroup(fun group -> let s = group.splitLayout.Value in (SplitView.window [First] s).Value,(SplitView.window [Second] s).Value)
                        onGroup(fun group ->
                            group.ts.moveTab(Tab(second),group.lorder.list |> List.findIndex((=) first))
                            group.onTabsReordered(second))
                        waitSplit()
                        onGroup(fun group -> group.tabActivate(Tab(first),false))
                        waitOperation()
                        let s,order = onGroup(fun group -> group.splitLayout.Value,group.lorder.list)
                        check (s.tree.first=Leaf(Occupied second) && s.tree.second=Leaf(Occupied first)
                               && List.findIndex((=) second) order < List.findIndex((=) first) order)
                              (sprintf "Dragging the pair's tabs into the other order did not swap the panes: %A, tabs %A" s order)
                    let mergedFrame = onGroup(fun group -> group.layoutFrame)
                    onGroup(fun group -> group.execute(EndSplit(Some source)))
                    waitOperation()
                    check (onGroup(fun group -> group.layout=GroupLayout.Single && group.windows.count=2)) "Merging lost a member"
                    check (handles |> List.take 2 |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).visibleBounds=mergedFrame)) "Merging did not restore the full group bounds"
                    // A window chosen from the list goes on the side asked for, beside the tab the
                    // menu was opened on, with no empty pane waiting for it.
                    do
                        let shown = onGroup(fun group -> group.topWindow)
                        let other = handles |> List.take 2 |> List.find((<>) shown)
                        onGroup(fun group -> group.placeBeside(shown,other,SideBySide,First))
                        waitSplit()
                        check (onGroup(fun group -> group.splitLayout |> Option.exists(fun s -> s.tree.axis=SideBySide && s.tree.first=Leaf(Occupied other) && s.tree.second=Leaf(Occupied shown))))
                              (sprintf "A window chosen to go on the left did not take the left of the tab: %A" (onGroup(fun group -> group.layout)))
                        check (onGroup(fun group -> group.emptyPaneHwnds.IsEmpty)) "Choosing a window first left an empty pane"
                        // The images moving the windows into the split go once they are in place:
                        // left over the group, topmost, they would hide the panes and take no clicks.
                        let frame = onGroup(fun group -> group.layoutFrame)
                        let pid = Diagnostics.Process.GetCurrentProcess().Id
                        // With the tab strip cut out of it the cover is most of the frame, not all of it.
                        let overlay () =
                            OS().windowsInZorder.list |> List.exists(fun window ->
                                let mutable owner = 0
                                WinUserApi.GetWindowThreadProcessId(window.hwnd,&owner) |> ignore
                                let bounds = window.bounds
                                owner=pid && window.isVisible && frame.completlyContains bounds &&
                                int64 bounds.width*int64 bounds.height*2L>int64 frame.width*int64 frame.height &&
                                (WinUserApi.GetWindowLong(window.hwnd,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& int64 WindowsExtendedStyles.WS_EX_TOPMOST)<>0L)
                        pumpUntil(fun () -> not(overlay()))
                        onGroup(fun group -> group.execute(EndSplit(Some shown)))
                        waitOperation()
                        // Above, as the menu offers too: the window chosen takes the top pane.
                        onGroup(fun group -> group.placeBeside(shown,other,Stacked,First))
                        waitSplit()
                        check (onGroup(fun group -> group.splitLayout |> Option.exists(fun s -> s.tree.axis=Stacked && s.tree.first=Leaf(Occupied other) && s.tree.second=Leaf(Occupied shown))))
                              (sprintf "A window chosen to go above did not take the top of the tab: %A" (onGroup(fun group -> group.layout)))
                        pumpUntil(fun () -> not(overlay()))
                        onGroup(fun group -> group.execute(EndSplit(Some shown)))
                        waitOperation()
                    // A window with a least size of its own gets a pane at least that size, the
                    // ratio moved for it: in a narrower pane it kept its size and lay over the pane
                    // beside it. With no room for it, the split is refused.
                    do
                        let shown = onGroup(fun group -> group.topWindow)
                        let other = handles |> List.take 2 |> List.find((<>) shown)
                        let form = forms |> List.find(fun form -> onHelper(fun () -> form.Handle)=other)
                        let frame = onGroup(fun group -> group.layoutFrame)
                        let wide = frame.width*3/5
                        // A notice, taken here rather than shown.
                        let alerts = ref []
                        Notice.install(fun _ _ message -> lock alerts (fun () -> alerts.Value <- message::alerts.Value))
                        onHelper(fun () -> form.MinimumSize <- Size(wide,100))
                        try
                            onGroup(fun group -> group.execute(SplitWith(other,SideBySide),current=shown))
                            waitSplit()
                            let s = onGroup(fun group -> group.splitLayout)
                            check s.IsSome "A window with a least size that fits beside the other was refused a split"
                            let pane = (SplitGeometry.paneRect (Dpi.scale SplitMetrics.gap) frame s.Value (SplitView.pathOf other s.Value).Value).Value
                            let visibleLeast = wide-(OS().windowFromHwnd(other).bounds.width-OS().windowFromHwnd(other).visibleBounds.width)
                            check (pane.width>=visibleLeast) (sprintf "A window's pane was narrower than its least width: %d of %d" pane.width visibleLeast)
                            // A divider's ratio keeps the least sizes read before: asked again at every
                            // step of a drag, each pane's app held the group thread up to the timeout.
                            let cacheOf (group:WindowGroup) =
                                (typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="paneLeastCache")).GetValue(group) :?> Map<IntPtr,Sz>
                            let cached = onGroup cacheOf
                            // Smaller, so the window takes any pane: read again, the cache would change.
                            onHelper(fun () -> form.MinimumSize <- Size(wide-40,100))
                            onGroup(fun group -> group.execute(SetRatio([],0.45)))
                            waitSplit()
                            check (onGroup cacheOf=cached) "A divider's ratio asked every pane for its least size again"
                            onGroup(fun group -> group.execute(EndSplit(Some shown)))
                            waitOperation()
                            onHelper(fun () -> form.MinimumSize <- Size(frame.width-Dpi.scale 60,100))
                            onGroup(fun group -> group.execute(SplitWith(other,SideBySide),current=shown))
                            waitOperation()
                            check (onGroup(fun group -> group.splitLayout.IsNone)) "A split with no room for a window's least width was not refused"
                            check (lock alerts (fun () -> alerts.Value)=[tr Strings.TabMenu.splitFailed]) (sprintf "A refused split did not say so once: %A" alerts.Value)
                        finally
                            onHelper(fun () -> form.MinimumSize <- Size(0,0))
                            onGroup(fun group -> if group.splitLayout.IsSome then group.execute(EndSplit(Some shown)))
                            waitOperation()
                        check (onGroup(fun group -> group.topWindow=shown))
                              "Changing the minimum size of a window behind the strip selected its tab"
                    let dragOf (group:WindowGroup) hwnd = box {sourceInFront=true; tab=Tab(hwnd);tabOffset=Pt();tabSize=Sz(100,24);layout=group.tabLayout }
                    // A tab from another group splits at an edge too, beside the tab shown.
                    let foreign = handles.[2]
                    onHelper(fun () -> forms.[2].Pinned <- false; forms.[2].Show())
                    let edgePoint = onGroup(fun group -> let frame = group.layoutFrame in Pt(frame.right-2,frame.y+frame.height/2))
                    // Just below a group's tabs, over its title bar, a tab is taken into the strip:
                    // it was offered that window's top edge, and let go there, split the group.
                    onGroup(fun group ->
                        let decorator = decoratorOf group
                        let strip = OS().windowFromHwnd(group.ts.hwnd)
                        let first = group.ts.tabSprites.list |> List.head |> fun (location,sprite) -> Rect(strip.ptToScreen(location),sprite.size)
                        let below = Pt(first.x+first.width/2,first.bottom+Dpi.scale 10)
                        let away = Pt(first.x+first.width/2,first.bottom+Dpi.scale 60)
                        // Only around the tabs: at the far end of the title bar, well beside them, a
                        // tab carried along it was taken into the group.
                        let frame = group.layoutFrame
                        let tabsRight = group.ts.tabSprites.list |> List.map(fun (location,sprite) -> strip.ptToScreen(location).x+sprite.size.width) |> List.max
                        let along = Pt(frame.right-Dpi.scale 10,first.y+first.height/2)
                        let near pt = match decorator.probe(dragOf group foreign,pt,fun _ -> 0.0) with NearStrip strip -> Some strip | Aimed _ -> None
                        check (near below=Some group.ts.hwnd) (sprintf "A point just below a group's tabs was not taken as its strip: %A below %A" below first)
                        check (along.x-tabsRight<=Dpi.scale 40 || near along=None) (sprintf "A point far beside a group's tabs was taken as its strip: %A, tabs end at %d" along tabsRight)
                        check (near away=None) (sprintf "A point well below a group's tabs was taken as its strip: %A below %A" away first))
                    // Tabs at the side: a tab dragged down past the last of the column comes out,
                    // its own or another group's; along the rest of the side it was taken in.
                    onGroup(fun group -> group.ts.dock <- TabDockRight)
                    waitOperation()
                    try
                        onGroup(fun group ->
                            let decorator = decoratorOf group
                            let strip = OS().windowFromHwnd(group.ts.hwnd)
                            let last = group.ts.tabSprites.list |> List.map(fun (location,sprite) -> Rect(strip.ptToScreen(location),sprite.size)) |> List.maxBy(fun r -> r.bottom)
                            let frame = group.layoutFrame
                            let below = Pt(last.x+last.width/2,last.bottom+Dpi.scale 40)
                            check (below.y<frame.bottom) (sprintf "No room below the column's last tab to test: %A in %A" last frame)
                            let nearAt pt hwnd = match decorator.probe(dragOf group hwnd,pt,fun _ -> 0.0) with NearStrip _ -> true | Aimed _ -> false
                            check (group.windows.contains source && not (nearAt below source)) "A tab dragged down past its column's last tab went back into the column"
                            check (not (nearAt below foreign)) "Another group's tab was taken in along the column's side, far below its tabs"
                            let beside = Pt(last.x+last.width/2,last.bottom+Dpi.scale 10)
                            check (nearAt beside foreign) "Another group's tab was not taken in just below the column's last tab")
                    finally
                        onGroup(fun group -> group.ts.dock <- TabDockTop)
                        waitOperation()
                    let shown = onGroup(fun group ->
                        let decorator = decoratorOf group
                        check (previewed decorator (dragOf group foreign,edgePoint)) "A tab from another group was not offered an edge"
                        decorator.clearPreview()
                        check (group.layout=GroupLayout.Single) "Cancelling another group's edge preview changed the layout"
                        check (previewed decorator (dragOf group foreign,edgePoint)) "Another group's edge could not be targeted again"
                        group.topWindow)
                    check (onGroup(fun group -> (decoratorOf group).commit(dragOf group foreign,edgePoint))) "A tab from another group was not dropped at an edge"
                    waitSplit()
                    check (onGroup(fun group -> group.splitLayout |> Option.exists(fun s -> s.tree.axis=SideBySide && s.tree.first=Leaf(Occupied shown) && s.tree.second=Leaf(Occupied foreign))))
                          (sprintf "A tab from another group did not take the edge's pane beside the tab shown: %A, shown %A, foreign %A" (onGroup(fun group -> group.layout)) shown foreign)
                    // With a tab behind chosen over the panes, a drop aims at that tab, the one shown,
                    // not at the panes parked out of sight. Both layouts remain available.
                    do
                        let behind = onGroup(fun group -> group.windows.items.list |> List.find(fun hwnd -> hwnd<>shown && hwnd<>foreign))
                        onGroup(fun group -> group.tabActivate(Tab(behind),false))
                        waitOperation()
                        check (onGroup(fun group -> (match group.layout with Parked _ -> true | _ -> false) && group.topWindow=behind)) "Choosing the tab behind did not park the panes"
                        let fourth = handles.[3]
                        onHelper(fun () -> forms.[3].Pinned <- false; forms.[3].Show())
                        let original = onGroup(fun group -> group.lorder.list)
                        let leftPoint = onGroup(fun group -> let frame = group.layoutFrame in Pt(frame.left+2,frame.y+frame.height/2))
                        check (onGroup(fun group -> previewed (decoratorOf group) (dragOf group fourth,leftPoint))) "The window shown over parked panes was not offered an edge"
                        check (onGroup(fun group -> (decoratorOf group).commit(dragOf group fourth,leftPoint))) "A drop beside the window shown over parked panes was refused"
                        waitSplit()
                        check (onGroup(fun group -> group.splitLayout |> Option.exists(fun s -> s.tree.first=Leaf(Occupied fourth) && s.tree.second=Leaf(Occupied behind))))
                              (sprintf "The drop did not split the window shown: %A" (onGroup(fun group -> group.layout)))
                        let expected = original |> List.collect(fun h -> if h=behind then [fourth;behind] else [h])
                        check (onGroup(fun group -> group.lorder.list=expected && group.layouts.Length=2)) "The new split moved away from its starting tab or replaced another split"
                        let saved = onGroup(fun group ->
                            group.lorder.list |> List.choose(fun h -> WindowSplitLayout.read h |> Option.map(fun (pane,_) -> h,pane)))
                        check (SplitPersistence.rebuildAll saved |> List.map SplitView.paneOrder = [[fourth;behind];[shown;foreign]]) "The native restart properties lost one of two splits"
                        let moved = [fourth;behind;shown;foreign]
                        onGroup(fun group -> group.run(SetTabOrder moved); group.tabActivate(Tab shown,false))
                        waitSplit()
                        check (onGroup(fun group -> group.lorder.list=moved && SplitView.paneOrder group.layout=[shown;foreign])) "Switching splits changed the tab order or lost the first split"
                        onGroup(fun group -> group.tabActivate(Tab behind,false))
                        waitSplit()
                        check (onGroup(fun group -> group.lorder.list=moved && SplitView.paneOrder group.layout=[fourth;behind])) "The second split did not return"
                        // A free tab is already selected when its drag starts. Restore both panes immediately.
                        let free = handles.[4]
                        onHelper(fun () -> forms.[4].Pinned <- false; forms.[4].Show())
                        onGroup(fun group -> group.addWindow(free,false); group.tabActivate(Tab free,false))
                        waitOperation()
                        check (onGroup(fun group -> group.topWindow=free && group.splitLayout.IsNone)) "The free tab did not cover the splits"
                        onGroup(fun group ->
                            let monitor = decoratorOf group :?> ITabStripMonitor
                            monitor.tabClick(MouseLeft,Tab free,TabBackground,MouseDown,group.ts.tabLocation(Tab free),Keys.None)
                            let target = decoratorOf group :?> IDragDropTarget
                            check (target.dragEnter (dragOf group free) (Pt(10,10))) "The free tab could not start a drag"
                            target.dragExit()
                            check (group.splitLayout |> Option.exists(fun s -> SplitView.windows s=[fourth;behind]))
                                  "Dragging the selected tab out exposed just one window of the previous split"
                            target.dragEnd())
                        waitSplit()
                        onHelper(fun () -> forms.[4].Hide(); forms.[4].Pinned <- true; forms.[4].Bounds <- Rectangle(-20000,-20000,640,480))
                        onGroup(fun group ->
                            group.tabActivate(Tab fourth,false)
                            let monitor = decoratorOf group :?> ITabStripMonitor
                            monitor.tabClick(MouseLeft,Tab fourth,TabBackground,MouseDown,group.ts.tabLocation(Tab fourth),Keys.None)
                            let target = decoratorOf group :?> IDragDropTarget
                            check (target.dragEnter (dragOf group fourth) (Pt(10,10))) "The pane could not start a drag"
                            target.dragExit()
                            target.dragEnd())
                        waitOperation()
                        check (onGroup(fun group -> group.topWindow=behind && group.splitLayout.IsNone && SplitView.paneOrder group.layout=[shown;foreign]))
                              "Dragging a pane out switched to a different parked split"
                        onHelper(fun () -> forms.[3].Hide(); forms.[3].Pinned <- true; forms.[3].Bounds <- Rectangle(-20000,-20000,640,480))
                        // Ending one split leaves the other intact.
                        onGroup(fun group -> group.tabActivate(Tab(shown),false))
                        waitSplit()
                        check (onGroup(fun group -> SplitView.paneOrder group.layout=[shown;foreign])) "The split did not come back as it was"
                        // Commands on a parked split mutate otherSplits in place without unparking it.
                        onHelper(fun () -> forms.[3].Pinned <- false; forms.[3].Show())
                        try
                            onGroup(fun group -> group.addWindow(fourth,false); group.tabActivate(Tab(behind),false))
                            waitOperation()
                            onGroup(fun group -> group.execute(SplitWith(fourth,SideBySide),current=behind))
                            waitSplit()
                            onGroup(fun group -> group.tabActivate(Tab(shown),false))
                            waitSplit()
                            check (onGroup(fun group -> group.layouts |> List.map SplitView.paneOrder = [[shown;foreign];[behind;fourth]]))
                                  "Could not establish second parked split for in-place edit test"
                            onGroup(fun group -> group.executeForPane(fourth,Swap None))
                            waitOperation()
                            check (onGroup(fun group -> group.topWindow=shown && group.layouts |> List.map SplitView.paneOrder = [[shown;foreign];[fourth;behind]]))
                                  "Acting on a parked split unparked it or lost its swap"
                            // Saving deletion of a parked split preserves the active split and cleans otherSplits.
                            let savedActive = onGroup(fun group -> group.splitLayout.Value)
                            let savedParked = onGroup(fun group -> (SplitView.layoutOf group.layouts.[1]).Value)
                            onGroup(fun group -> group.execute(ReplaceLayout None,parkedLayouts=[savedActive]))
                            waitOperation()
                            check (onGroup(fun group -> group.splitLayout=Some savedActive && group.layouts.Length=1))
                                  "Deleting another parked split collapsed or changed the active split"
                            // Single + parkedLayouts promotes; Parked + deleted parked drops the deleted split.
                            onGroup(fun group -> group.execute(EndSplit(Some shown)))
                            waitOperation()
                            onGroup(fun group -> group.execute(ReplaceLayout None,parkedLayouts=[savedActive;savedParked]))
                            waitOperation()
                            check (onGroup(fun group -> match group.layout with Parked s -> s=savedActive && group.layouts.Length=2 | _ -> false))
                                  "Replacing layouts on a single view did not promote the surviving split"
                            onGroup(fun group -> group.execute(ReplaceLayout None,parkedLayouts=[savedActive]))
                            waitOperation()
                            check (onGroup(fun group -> match group.layout with Parked s -> s=savedActive && group.layouts.Length=1 | _ -> false))
                                  "Deleting an extra parked split left stale parked splits behind"
                            onGroup(fun group -> group.execute(ReplaceLayout None,parkedLayouts=[]))
                            waitOperation()
                            check (onGroup(fun group -> group.layout=GroupLayout.Single && group.layouts.IsEmpty))
                                  "Deleting all parked splits left stale parked splits behind"
                            onGroup(fun group -> group.execute(SplitWith(foreign,SideBySide),current=shown))
                            waitSplit()
                        finally
                            onGroup(fun group -> if group.windows.contains fourth then group.removeWindow fourth)
                            onHelper(fun () -> forms.[3].Hide(); forms.[3].Pinned <- true; forms.[3].Bounds <- Rectangle(-20000,-20000,640,480))
                        // BatchDragWindows hides a split's windows without EVENT_OBJECT_HIDE dropping them.
                        try
                            onHelper(fun () -> BatchDragWindows.hide shown; BatchDragWindows.hide foreign)
                            onGroup(fun group -> group.main(foreign,WinEvent.EVENT_OBJECT_HIDE))
                            onGroup(fun _ -> ())
                            check (onGroup(fun group -> group.windows.contains foreign && group.splitLayout |> Option.exists(fun s -> SplitView.windows s=[shown;foreign])))
                                  "EVENT_OBJECT_HIDE removed a window hidden for batch drag"
                        finally
                            onHelper(fun () -> BatchDragWindows.restore shown; BatchDragWindows.restore foreign)
                    // A tab behind chosen right after a swap, while the panes are still moving, fills
                    // the group's frame. It waited at the host pane's rectangle, and the change of front
                    // window dropped its placement as it would a stale follower's: it stayed pane-sized,
                    // and the group took that for its frame.
                    do
                        let frameBefore = onGroup(fun group -> group.layoutFrame)
                        // Slow to place, as a browser and an editor are, so the swap is still under way.
                        onHelper(fun () -> for form in forms |> List.take 3 do form.Delay <- 80)
                        try
                            // Swapping the sides by dragging a pane's tab to the other edge: the tab
                            // leaves the strip, which takes its window out of the group, so the other
                            // pane fills the group; dropped, it joins again and splits the group anew.
                            for round in 1..3 do
                                let left = onGroup(fun group -> (SplitView.window [First] group.splitLayout.Value).Value)
                                let other = onGroup(fun group -> (SplitView.window [Second] group.splitLayout.Value).Value)
                                onGroup(fun group ->
                                    group.removeWindow left
                                    OS().windowFromHwnd(left).hideOffScreen(None))
                                for _ in 1..40 do (Application.DoEvents(); Thread.Sleep(1))
                                // Dropped at once, while the other pane is still filling the group, and
                                // named with the tab behind as its partner, as the strip did when the
                                // dragged tab was the one in front.
                                onGroup(fun group -> group.dropTab(left,SplitAt([],SideBySide,Second),partner))
                                waitOperation()
                                let frame,s = onGroup(fun group -> group.layoutFrame,group.splitLayout)
                                check (frame=frameBefore) (sprintf "Swap %d by drag changed the group's frame from %A to %A" round frameBefore frame)
                                check (s |> Option.exists(fun s -> s.tree.first=Leaf(Occupied other) && s.tree.second=Leaf(Occupied left)))
                                      (sprintf "Swap %d by drag did not pair the dropped tab with the pane shown: %A" round s)
                            onGroup(fun group -> group.tabActivate(Tab(partner),false))
                            waitOperation()
                        finally onHelper(fun () -> for form in forms |> List.take 3 do form.Delay <- 0)
                        let frameAfter,shown = onGroup(fun group -> group.layoutFrame),OS().windowFromHwnd(partner).visibleBounds
                        check (frameAfter=frameBefore && shown=frameBefore)
                              (sprintf "A tab behind chosen after swaps did not fill the group: frame %A then %A, tab at %A" frameBefore frameAfter shown)
                        onGroup(fun group -> group.tabActivate(Tab(source),false))
                        waitSplit()
                    // The panes' tabs stay a run of their own: another tab dropped among them goes
                    // after them, and a pane's tab dragged out of it ends a split of two. Parted, they
                    // still made a split, with nothing in the strip to show it.
                    do
                        let panes = onGroup(fun group -> SplitView.windows group.splitLayout.Value)
                        let behind = onGroup(fun group -> group.lorder.list |> List.find(fun hwnd -> not (List.contains hwnd panes)))
                        let indexIn (order:IntPtr list) hwnd = List.findIndex ((=) hwnd) order
                        onGroup(fun group ->
                            let others = group.lorder.list |> List.filter((<>) behind)
                            let firstPane = others |> List.find(fun hwnd -> List.contains hwnd panes)
                            group.ts.moveTab(Tab behind,indexIn others firstPane+1)
                            group.onTabsReordered(behind))
                        waitOperation()
                        let order,kept = onGroup(fun group -> group.lorder.list,group.splitLayout |> Option.map SplitView.windows)
                        let paneIndices = panes |> List.map (indexIn order) |> List.sort
                        check (kept=Some panes && List.last paneIndices-List.head paneIndices=1 && indexIn order behind>List.last paneIndices)
                              (sprintf "A tab dropped among the panes' tabs parted them or ended the split: %A, panes %A, behind %A, split %A" order panes behind kept)
                        let leaving = order |> List.find(fun hwnd -> List.contains hwnd panes)
                        onGroup(fun group ->
                            group.ts.moveTab(Tab leaving,group.lorder.list.Length-1)
                            group.onTabsReordered(leaving))
                        waitOperation()
                        check (onGroup(fun group -> group.layout=GroupLayout.Single && group.windows.count=3))
                              (sprintf "A pane's tab dragged away from the other's did not end the split, or took a window out of the group: %A" (onGroup(fun group -> group.layout)))
                    onGroup(fun group -> group.execute(EndSplit(Some source)))
                    waitOperation()
                    onGroup(fun group -> group.removeWindow foreign)
                    // A tab dragged here joins put away off screen, and on top, as the window the drag
                    // activated. The split takes its frame from the tab shown, which it pairs with:
                    // taken from the top window, it was laid out off screen and that window vanished.
                    do
                        let frameBefore = onGroup(fun group -> group.layoutFrame)
                        let away = OS().windowFromHwnd(foreign)
                        away.hideOffScreen(None)
                        for hwnd in onGroup(fun group -> group.windows.items.list) do OS().windowFromHwnd(hwnd).insertAfter(foreign)
                        check (not (OS().isOnScreen away.bounds)) "hideOffScreen left the joining window on screen"
                        onGroup(fun group -> group.dropTab(foreign,SplitAt([],SideBySide,Second),shown))
                        waitSplit()
                        check (onGroup(fun group -> group.layoutFrame)=frameBefore)
                              (sprintf "A dropped tab's split was laid out at %A, not over the group at %A" (onGroup(fun group -> group.layoutFrame)) frameBefore)
                        onGroup(fun group -> group.execute(EndSplit(Some source)))
                        waitOperation()
                        onGroup(fun group -> group.removeWindow foreign)
                    onHelper(fun () -> forms.[2].Hide(); forms.[2].Pinned <- true; forms.[2].Bounds <- Rectangle(-20000,-20000,640,480))
                    waitOperation()
                    onHelper(fun () ->
                        for form in forms |> List.take 2 do
                            form.Pinned <- true
                            form.Hide()
                            form.Bounds <- Rectangle(-20000,-20000,640,480))
                    for _ in 1..5 do
                        onHelper(fun () -> OS().windowFromHwnd(handles.Head).showWindow(ShowWindowCommands.SW_SHOWMINNOACTIVE))
                        pumpUntil(fun () -> handles |> List.take count |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMinimized))
                        pumpUntil(fun () -> onGroup(fun group -> not group.ts.visible))
                        onHelper(fun () -> OS().windowFromHwnd(handles.Head).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                        pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle) && (handles |> List.take count |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized))))
                        pumpUntil(fun () -> onGroup(fun group -> group.ts.visible))
                    // A visible window joining the minimized group restores it, so closing that
                    // window afterwards leaves the previous tab showing.
                    let joining = handles.[1]
                    let isMinimized hwnd = OS().windowFromHwnd(hwnd).isMinimized
                    onHelper(fun () -> OS().windowFromHwnd(handles.Head).showWindow(ShowWindowCommands.SW_SHOWMINNOACTIVE))
                    pumpUntil(fun () -> isMinimized handles.Head && isMinimized joining && onGroup(fun group -> group.isPlacementIdle))
                    onGroup(fun group -> group.removeWindow joining)
                    onHelper(fun () -> OS().windowFromHwnd(joining).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    pumpUntil(fun () -> not(isMinimized joining))
                    onGroup(fun group -> group.addWindow(joining,false))
                    pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
                    check (not(isMinimized handles.Head)) "A visible window joining a minimized group left the other tabs minimized"
                    check (referenceOS.windowFromHwnd(joining).zorder < referenceOS.windowFromHwnd(handles.Head).zorder) "The restored tab covered the window that joined the group"
                    check (onGroup(fun group -> group.ts.visible && OS().windowFromHwnd(group.hwnd).isVisible)) "Joining a minimized group left the native tab strip hidden"
                    check (onGroup(fun group -> OS().windowFromHwnd(group.hwnd).zorder < OS().windowFromHwnd(joining).zorder)) "Joining a minimized group left the tab strip behind the new window"
                    // Owned popups can be hidden by Windows after our visibility update.
                    // A foreground notification must reconcile the HWND even if the tab order is unchanged.
                    onGroup(fun group -> invoke "handleWindowEvent" group [|box joining; box WinEvent.EVENT_SYSTEM_FOREGROUND|] |> ignore)
                    onGroup(fun group ->
                        OS().windowFromHwnd(group.hwnd).hide()
                        invoke "handleWindowEvent" group [|box joining; box WinEvent.EVENT_SYSTEM_FOREGROUND|] |> ignore)
                    check (onGroup(fun group -> OS().windowFromHwnd(group.hwnd).isVisible)) "Foreground reconciliation left an externally hidden tab strip invisible"
                    // Snapping and maximizing can hide an owned strip without a foreground event.
                    // Its location event must restore the strip even though the desired state stayed visible.
                    onGroup(fun group ->
                        OS().windowFromHwnd(group.hwnd).hide()
                        invoke "handleWindowEvent" group [|box joining; box WinEvent.EVENT_OBJECT_LOCATIONCHANGE|] |> ignore)
                    check (onGroup(fun group -> OS().windowFromHwnd(group.hwnd).isVisible)) "Location reconciliation left an externally hidden tab strip invisible"
                    onGroup(fun group -> group.removeWindow joining)
                    check (onGroup(fun group -> group.ts.visible)) "Closing the joined window minimized its group again"
                    onGroup(fun group ->
                        // Count the synchronous join only. The icon can arrive on a later turn.
                        let rendered = typeof<TabStrip>.GetProperty("renderCount",flags ||| BindingFlags.Public)
                        let frames() = rendered.GetValue(group.ts) :?> int64
                        let before = frames()
                        group.addWindow(joining,false)
                        check (frames()=before+1L) "Joining a visible group did not paint its completed strip exactly once"
                        check (group.ts.visibleTabs |> List.contains (Tab joining)) "The joined tab was missing from the strip")
                    pumpUntil(fun () -> onGroup(fun group -> group.windows.count=count && group.isPlacementIdle))
                    // The tab that starts a minimize or restore is already there. A request for it is
                    // never acknowledged, and while still queued that tab's next change looked like the
                    // group's own, so the rest of the group did not follow it.
                    let requested hwnd = onGroup(fun group ->
                        let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="requestedMinimizeStates")
                        (field.GetValue(group) :?> Collections.Generic.Dictionary<IntPtr,bool>).ContainsKey hwnd)
                    onHelper(fun () -> OS().windowFromHwnd(handles.Head).showWindow(ShowWindowCommands.SW_SHOWMINNOACTIVE))
                    pumpUntil(fun () -> isMinimized joining && onGroup(fun group -> group.isPlacementIdle))
                    check (not(requested handles.Head)) "Minimizing a tab left a request for that tab"
                    onHelper(fun () -> OS().windowFromHwnd(handles.Head).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    pumpUntil(fun () -> not(isMinimized joining) && onGroup(fun group -> group.isPlacementIdle))
                    check (not(requested handles.Head)) "Restoring a tab left a request for that tab"
                // Notepad reports an unchanged location as focus leaves. Completion must not
                // mistake that event for permission to reactivate the previous tab.
                do
                    waitOperation()
                    use outside = new Form(ShowInTaskbar=false)
                    outside.Show()
                    let outsideHwnd = outside.Handle
                    OS().windowFromHwnd(outsideHwnd).setForeground(true)
                    // A hidden desktop may refuse foreground activation altogether.
                    let foreground = WinUserApi.GetForegroundWindow()
                    onGroup(fun group ->
                        group.foreground <- group.topWindow
                        group.main(group.topWindow,WinEvent.EVENT_OBJECT_LOCATIONCHANGE)
                        invoke "handleWindowEvent" group [|box outsideHwnd; box WinEvent.EVENT_SYSTEM_FOREGROUND|] |> ignore
                        typeof<WindowGroup>.GetField("reconcilePlacementState",flags).SetValue(group,true)
                        invoke "finishPlacementReconciliation" group [||] |> ignore)
                    waitOperation()
                    check (WinUserApi.GetForegroundWindow()=foreground)
                          "An unchanged location event stole focus back after the user left the group"
                onGroup(fun group ->
                    // Benchmark direct production operations separately from
                    // queued OS notifications generated by synthetic rapid loops.
                    let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="hookCleanup")
                    let cell = field.GetValue(group)
                    let hooks = cell.GetType().GetProperty("value").GetValue(cell) :?> Map2<IntPtr,IDisposable>
                    hooks.values.iter(fun hook -> hook.Dispose())
                    let empty = hooks.items.map(fun (hwnd,_) -> hwnd, {new IDisposable with member _.Dispose() = ()})
                    cell.GetType().GetMethod("set").Invoke(cell,[|box (Map2(empty))|]) |> ignore)
                if count=2 then
                    // Reorder may arrive between native placement and its stacking correction.
                    // Hold that phase by notification, rather than guessing its duration.
                    waitOperation()
                    let source,order = onGroup(fun group -> group.topWindow,group.zorder.value)
                    let follower = order.tail.head
                    let stacking() =
                        let windows = Win32Helper.GetWindowsInZOrder()
                        Array.IndexOf(windows,follower),Array.IndexOf(windows,source)
                    let restoreOrder group = invoke "restoreOrderIfIdle" group [|box order|] |> ignore
                    let followerForm = forms.[handles |> List.findIndex((=)follower)]
                    for command in [ShowWindowCommands.SW_SHOWMAXIMIZED;ShowWindowCommands.SW_SHOWNOACTIVATE] do
                        onHelper(fun () -> OS().windowFromHwnd(source).showWindow(command))
                        // Drain placement's strip/shadow refresh on the group STA before arming the
                        // follower pause, so an async shadow sync cannot restack the owner chain mid-check.
                        onGroup(fun group ->
                            let top = OS().windowFromHwnd(source)
                            let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                            let cell = field.GetValue(group)
                            cell.GetType().GetMethod("set").Invoke(cell,[|box (Some(top.bounds,top.placement,top.visibleBounds))|]) |> ignore)
                        onGroup ignore
                        use entered = new ManualResetEventSlim(false)
                        use resume = new ManualResetEventSlim(false)
                        onHelper(fun () -> followerForm.HoldNextPositionChanged(source,entered,resume))
                        let focused = WinUserApi.GetForegroundWindow()
                        try
                            onGroup(fun group -> invoke "updatePlacements" group [||] |> ignore)
                            check (entered.Wait(10000)) "Follower placement did not enter its stacking-correction phase"
                            let topmost () =
                                let pid = Diagnostics.Process.GetCurrentProcess().Id
                                OS().windowsInZorder.list |> List.filter(fun window ->
                                    let mutable owner = 0
                                    WinUserApi.GetWindowThreadProcessId(window.hwnd,&owner) |> ignore
                                    owner=pid && window.isVisible &&
                                    (WinUserApi.GetWindowLong(window.hwnd,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& int64 WindowsExtendedStyles.WS_EX_TOPMOST)<>0L)
                                |> List.map(fun window -> window.hwnd,window.bounds)
                            let f,s = stacking()
                            check (f>=0 && f<s)
                                  (sprintf "Placement fixture did not temporarily raise the follower: follower %d source %d, our topmost windows %A, foreground %A"
                                       f s (topmost()) (WinUserApi.GetForegroundWindow()))
                            // Deliver the previous restore's delayed check while the new placement is held.
                            onGroup restoreOrder
                            let f,s = stacking()
                            check (f>=0 && f<s) "A delayed restore changed the stacking order during placement"
                            onGroup(fun group -> invoke "handleWindowEvent" group [|box follower;box WinEvent.EVENT_OBJECT_REORDER|] |> ignore)
                            check (onGroup(fun group -> group.topWindow=source && group.ts.zorder.head=Tab(source)))
                                  "A placement reorder changed the selected tab before completion"
                        finally resume.Set()
                        waitOperation()
                        let f,s = stacking()
                        check (onGroup(fun group -> group.topWindow=source) && s>=0 && s<f)
                              "Placement completion did not keep the original tab above its follower"
                        check (WinUserApi.GetForegroundWindow()=focused) "Background placement stole the foreground"
                    // A late native raise still needs correcting once placement is idle.
                    onGroup(fun group ->
                        OS().windowFromHwnd(follower).insertAfter(WindowHandleTypes.HWND_TOP)
                        OS().windowFromHwnd(source).insertAfter(follower)
                        let f,s = stacking()
                        check (f>=0 && f<s) "Could not stage a late native raise after placement"
                        restoreOrder group
                        let f,s = stacking()
                        check (s>=0 && s<f) "An idle restore left the follower above the selected window")
                    // Reproduce an owned strip being hidden after the early restore events.
                    // No foreground event or click is allowed to repair it for us.
                    let joining = handles.[1]
                    onGroup(fun group -> group.minimizeAll())
                    pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle) && handles |> List.take 2 |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMinimized))
                    onGroup(fun group -> group.removeWindow joining)
                    onHelper(fun () -> OS().windowFromHwnd(joining).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    onHelper(fun () -> forms.Head.Delay <- 300)
                    try
                        onGroup(fun group -> group.addWindow(joining,false))
                        onGroup(fun group ->
                            check (not group.isPlacementIdle) "Restore completed before the late-hide fixture"
                            OS().windowFromHwnd(group.hwnd).hide())
                        pumpUntil(fun () -> onGroup(fun group ->
                            let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="minimizeStateTimer")
                            group.isPlacementIdle && OS().windowFromHwnd(group.hwnd).isVisible && not((field.GetValue(group) :?> System.Windows.Forms.Timer).Enabled)))
                        check (not(OS().windowFromHwnd(handles.Head).isMinimized)) "Restore completion left an existing tab minimized"
                        check (onGroup(fun group -> OS().windowFromHwnd(group.hwnd).zorder < OS().windowFromHwnd(joining).zorder)) "Restore completion left the strip behind the joined window"
                    finally onHelper(fun () -> forms.Head.Delay <- 0)
                    // Live Neovide snapshot: the strip is visible and has the right owner,
                    // but SWP_NOOWNERZORDER has left it behind that owner. No click follows.
                    onGroup(fun group ->
                        let strip = OS().windowFromHwnd(group.hwnd)
                        strip.insertAfter(WindowHandleTypes.HWND_BOTTOM)
                        check strip.isVisible "Layering fixture unexpectedly hid the strip"
                        check (strip.zorder > OS().windowFromHwnd(joining).zorder) "Layering fixture did not put the strip behind its owner"
                        invoke "watchMinimizeCompletion" group [||] |> ignore)
                    pumpUntil(fun () -> onGroup(fun group ->
                        let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="minimizeStateTimer")
                        not((field.GetValue(group) :?> System.Windows.Forms.Timer).Enabled)))
                    check (onGroup(fun group -> OS().windowFromHwnd(group.hwnd).zorder < OS().windowFromHwnd(joining).zorder)) "Visible tab strip stayed behind its owner after restore reconciliation"
                    onGroup(fun group ->
                        let top = OS().windowFromHwnd(group.topWindow)
                        let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                        let cell = field.GetValue(group)
                        cell.GetType().GetMethod("set").Invoke(cell,[|box (Some(top.bounds,top.placement,top.visibleBounds))|]) |> ignore
                        invoke "updatePlacements" group [||] |> ignore
                        let strip = OS().windowFromHwnd(group.hwnd)
                        strip.hide()
                        strip.insertAfter(WindowHandleTypes.HWND_BOTTOM))
                    pumpUntil(fun () -> onGroup(fun group ->
                        let strip = OS().windowFromHwnd(group.hwnd)
                        group.isPlacementIdle && strip.isVisible && strip.zorder < OS().windowFromHwnd(group.topWindow).zorder))
                onGroup(fun group ->
                    let actual = invoke "inZorder" group [|box group.windows.items|] :?> List2<IntPtr>
                    let expected = group.windows.items.sortBy(fun hwnd -> referenceOS.windowFromHwnd(hwnd).zorder)
                    check (actual.list=expected.list) "Group order differs from native order"
                    let lowest (panes:IntPtr list) = invoke "lowestPane" group [|box panes|] :?> IntPtr option
                    check (lowest []=None && lowest [handles.Head]=Some handles.Head &&
                           lowest actual.list=List.tryLast expected.list)
                          "Split panes chose the wrong bottom window"
                    check (lowest [handles.Head;IntPtr.Zero;IntPtr(-1)]=Some IntPtr.Zero)
                          "Missing panes lost their stable fallback order"
                    let subset = List2([handles.Head])
                    let selected = invoke "inZorder" group [|box subset|] :?> List2<IntPtr>
                    check (selected.list=[handles.Head]) "Ordering ignored its requested subset")
                onGroup(fun group ->
                    let strip = group.ts
                    check (strip.rowTabs=List.map strip.rowTab strip.lorder.list) "Carried and target tab placement disagree"
                    let order = group.zorder.value
                    let visible hwnd = not (WinUserApi.IsIconic hwnd)
                    let top = order.tryFind visible
                    let measure lookup =
                        let timer = Stopwatch.StartNew()
                        for _ in 1..2000 do
                            check (lookup()=top) "Wrong top window during a title-bar move"
                        timer.Elapsed.TotalMilliseconds
                    let before = measure (fun () -> order.where(visible).tryHead)
                    let after = measure (fun () -> order.tryFind visible)
                    printfn "PERF %dtabs-titlebar-top-2000 before=%.3fms after=%.3fms" count before after)
                samples (sprintf "%dtabs-legacy-order-control" count) 100 (fun group _ ->
                    group.windows.items.sortBy(fun hwnd -> referenceOS.windowFromHwnd(hwnd).zorder) |> ignore)
                samples (sprintf "%dtabs-order" count) 100 (fun group _ -> invoke "inZorder" group [|box group.windows.items|] |> ignore)
                let bounds = Rect(Pt(-20000,-20000),Sz(640,480))
                waitOperation()
                // These identical helpers have been restored at different times. Wait for
                // DWM to report matching resize borders before measuring redundant moves.
                let helpers = handles |> List.take count |> List.map referenceOS.windowFromHwnd
                let borders (window:Window) =
                    let own,seen = window.bounds,window.visibleBounds
                    seen.x-own.x,seen.y-own.y,own.width-seen.width,own.height-seen.height
                pumpUntil(fun () ->
                    let (left,_,_,_) as expected = borders helpers.Head
                    left>0 && helpers |> List.forall(fun w -> not w.isMinimized && borders w=expected))
                let setBounds (group:WindowGroup) (target:Rect) =
                    let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                    let cell = field.GetValue(group)
                    // The visible frame as the group records it: the target less the window's own borders.
                    let head = OS().windowFromHwnd(handles.Head)
                    let own,seen = head.bounds,head.visibleBounds
                    let frame = Rect(Pt(target.x+seen.x-own.x,target.y+seen.y-own.y),
                                     Sz(target.width-(own.width-seen.width),target.height-(own.height-seen.height)))
                    let value = Some(target,head.placement,frame)
                    cell.GetType().GetMethod("set").Invoke(cell,[|box value|]) |> ignore
                if count=2 then
                    // Tabs sit on the frame the user sees; a sizable window's rect also holds
                    // invisible resize borders, which put left-aligned tabs past its left edge.
                    let window = Win32Helper.GetWindowRectangle(handles.Head)
                    let visible = Win32Helper.GetVisibleWindowRectangle(handles.Head)
                    check (visible.Left>window.Left && visible.Right<window.Right && visible.Top>=window.Top) (sprintf "Visible frame %A keeps the resize borders of %A" visible window)
                    let frame = Rect(bounds.location.add(Pt(8,0)),bounds.size.add(Sz(-16,-8)))
                    check (FollowerPlacement.frameTarget bounds frame bounds (frame.move(100,0))=bounds)
                          "A stale pre-restore frame shifted the follower"
                    check (FollowerPlacement.frameTarget bounds (Rect(Pt(0,0),Sz(1920,1080))) bounds frame=bounds)
                          "A stale pre-restore source frame shifted the follower"
                    check (FollowerPlacement.frameTarget bounds frame bounds bounds=frame)
                          "A borderless follower did not take the visible frame"
                    // Chromium's GPU child window can remain permanently offset after concurrent
                    // placement; realignCompositionChild must move both direct and nested ones to (0, 0).
                    do
                        let instance = WinBaseApi.GetModuleHandle(IntPtr.Zero)
                        let proc = WNDPROC(fun hwnd msg wp lp -> WinUserApi.DefWindowProc(hwnd,msg,wp,lp))
                        let mutable wc = WNDCLASS()
                        wc.lpfnWndProc <- proc
                        wc.hInstance <- instance
                        wc.lpszClassName <- "Intermediate D3D Window"
                        let registered = WinUserApi.RegisterClass(ref wc)
                        use parent = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),Size=Size(400,300))
                        use host = new Control(Bounds=Rectangle(10,10,200,150))
                        parent.Controls.Add(host)
                        parent.Show()
                        let createChild (owner:IntPtr) =
                            WinUserApi.CreateWindowEx(0,wc.lpszClassName,"",WindowsStyles.WS_CHILD ||| WindowsStyles.WS_VISIBLE,0,0,200,150,owner,IntPtr.Zero,instance,IntPtr.Zero)
                        let childOrigin (owner:IntPtr) (child:IntPtr) =
                            let mutable origin = POINT()
                            let mutable rect = RECT()
                            check (WinUserApi.ClientToScreen(owner,&origin)<>0 && WinUserApi.GetWindowRect(child,&rect)) "Could not read composition child origin"
                            rect.Left-origin.X,rect.Top-origin.Y
                        let direct = createChild parent.Handle
                        let mutable nested = IntPtr.Zero
                        try
                            check (direct<>IntPtr.Zero) "Could not create direct composition child fixture"
                            let parentWindow = OS().windowFromHwnd(parent.Handle)
                            check (not (parentWindow.realignCompositionChild())) "Aligned direct composition child was moved unnecessarily"
                            WinUserApi.SetWindowPos(direct,IntPtr.Zero,-120,-40,0,0,SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
                            check (childOrigin parent.Handle direct = (-120,-40)) "Direct composition child fixture was not offset"
                            check (parentWindow.realignCompositionChild()) "Displaced direct composition child was not realigned"
                            pumpUntil(fun () -> childOrigin parent.Handle direct = (0,0))
                            check (not (parentWindow.realignCompositionChild())) "Realigned direct composition child still reported displaced"
                            WinUserApi.DestroyWindow(direct) |> ignore
                            nested <- createChild host.Handle
                            check (nested<>IntPtr.Zero) "Could not create nested composition child fixture"
                            WinUserApi.SetWindowPos(nested,IntPtr.Zero,-80,-30,0,0,SetWindowPosFlags.SWP_NOSIZE ||| SetWindowPosFlags.SWP_NOZORDER ||| SetWindowPosFlags.SWP_NOACTIVATE) |> ignore
                            check (childOrigin host.Handle nested = (-80,-30)) "Nested composition child fixture was not offset"
                            check (parentWindow.realignCompositionChild()) "Displaced nested composition child was not realigned"
                            pumpUntil(fun () -> childOrigin host.Handle nested = (0,0))
                        finally
                            if WinUserApi.IsWindow direct then WinUserApi.DestroyWindow(direct) |> ignore
                            if nested<>IntPtr.Zero && WinUserApi.IsWindow nested then WinUserApi.DestroyWindow(nested) |> ignore
                            if registered then WinUserApi.UnregisterClass(wc.lpszClassName,instance) |> ignore
                            GC.KeepAlive(proc)
                    onGroup(fun group ->
                        let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                        let cell = field.GetValue(group)
                        cell.GetType().GetMethod("set").Invoke(cell,[|box (Some(bounds,OS().windowFromHwnd(handles.Head).placement,frame))|]) |> ignore
                        check (group.bounds.value=Some(frame)) "Tabs were not placed on the visible window frame"
                        check (group.placementBounds=bounds) "Grouped windows were not restored to the full window rect")
                onGroup(fun group -> setBounds group bounds; invoke "updatePlacements" group [||] |> ignore)
                samples (sprintf "%dtabs-repeat-placement" count) 20 (fun group _ -> invoke "updatePlacements" group [||] |> ignore)
                if count=2 then
                    waitForOrder()
                    onGroup(fun group ->
                        for _ in 1..2 do invoke "checkRestoredOrder" group [|box group.zorder.value|] |> ignore
                        check ((restoreChecks group).Count=2 && not(orderSettled group))
                              "Overlapping restore checks were treated as settled")
                waitForOrder()
                check (onGroup(fun group -> group.zorder.value.list.Tail |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).bounds=bounds))) (sprintf "Tabs did not take the group bounds, so every placement moves them again: %A" (onHelper(fun () -> forms |> List.take count |> List.map(fun form -> form.MinimumSize))))
                let changes = forms |> List.sumBy(fun form -> form.Changes)
                onGroup(fun group -> invoke "updatePlacements" group [||] |> ignore)
                pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
                check (forms |> List.sumBy(fun form -> form.Changes) = changes) (sprintf "Unchanged placement sent native positioning messages: %A" (handles |> List.take count |> List.map(fun hwnd -> let w=OS().windowFromHwnd(hwnd) in w.bounds.ToString(),w.placement.showCmd)))
                samples (sprintf "%dtabs-move" count) 20 (fun group index ->
                    setBounds group (bounds.move(index%2*10,0))
                    invoke "updatePlacements" group [||] |> ignore)
                preparedSamples (sprintf "%dtabs-minimize" count) 10 (fun group -> group.restoreAll()) (fun group _ -> group.minimizeAll())
                preparedSamples (sprintf "%dtabs-restore" count) 10 (fun group -> group.minimizeAll()) (fun group _ -> group.restoreAll())
                check (handles |> List.take count |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized))) "Restore left minimized windows"
                if count=2 then
                    // Hold the deferred phase so the worker-only completion race is deterministic.
                    onGroup(fun group -> group.restoreAll(); (transitionTimer group).Stop())
                    pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
                    try
                        onGroup(fun group ->
                            let timer = transitionTimer group
                            timer.Interval <- 1000
                            timer.Start())
                        waitOperation()
                        check (onGroup(fun group -> not((transitionTimer group).Enabled))) "Restore reconciliation remained pending before maximize"
                    finally onGroup(fun group -> (transitionTimer group).Interval <- 16)
                let normal = OS().windowFromHwnd(handles.Head).placement
                let applyPlacement (group:WindowGroup) command =
                    let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                    let cell = field.GetValue(group)
                    let value = Some(bounds,{normal with showCmd=command},bounds)
                    cell.GetType().GetMethod("set").Invoke(cell,[|box value|]) |> ignore
                    invoke "updatePlacements" group [||] |> ignore
                preparedSamples (sprintf "%dtabs-maximize-followers" count) 10
                    (fun group -> applyPlacement group ShowWindowCommands.SW_SHOWNORMAL)
                    (fun group _ -> applyPlacement group ShowWindowCommands.SW_SHOWMAXIMIZED)
                check (onGroup(fun group -> group.zorder.value.list.Tail |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMaximized))) "Maximize left normal followers"
                check (Win32Helper.GetMinMaxAnimation()=animationPreference) "Maximize changed the user's animation preference"
                onGroup(fun group -> applyPlacement group ShowWindowCommands.SW_SHOWNORMAL)
                pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
                if count=2 then
                    let selected = onGroup(fun group -> group.zorder.value.tail.head)
                    let source = onGroup(fun group -> group.topWindow)
                    onHelper(fun () -> OS().windowFromHwnd(source).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED))
                    withPoolHeld(fun () -> onGroup(fun group ->
                        applyPlacement group ShowWindowCommands.SW_SHOWMAXIMIZED
                        group.tabActivate(Tab selected,false)))
                    waitOperation()
                    onGroup(fun group -> group.run(SetActiveTabIcon(Some (EmojiChoice.prefix+"🚀"))))
                    check (iconTarget=selected) "Emoji choice did not follow the newly activated tab"
                    check (OS().windowFromHwnd(selected).isMaximized) "Selecting a tab cancelled its pending maximize"
                    onHelper(fun () -> for hwnd in handles |> List.take count do OS().windowFromHwnd(hwnd).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED))
                    check (handles |> List.take count |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMaximized)) "Restore probe needs maximized fixtures"
                    let source = onGroup(fun group -> group.topWindow)
                    onHelper(fun () -> OS().windowFromHwnd(source).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    withPoolHeld(fun () -> onGroup(fun group ->
                        applyPlacement group ShowWindowCommands.SW_SHOWNORMAL
                        group.tabActivate(Tab(group.zorder.value.tail.head),false)))
                    waitOperation()
                    check (not(OS().windowFromHwnd(onGroup(fun group -> group.topWindow)).isMaximized)) "Selecting a tab cancelled its pending restore"
                    onHelper(fun () -> for hwnd in handles |> List.take count do OS().windowFromHwnd(hwnd).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    onGroup(fun group -> applyPlacement group ShowWindowCommands.SW_SHOWNORMAL)
                    waitOperation()
                    let source,target = onGroup(fun group -> group.topWindow,group.zorder.value.tail.head)
                    onHelper(fun () ->
                        (forms |> List.find(fun form -> form.Handle=source)).Pinned <- false
                        OS().windowFromHwnd(source).move(Rect(Pt(100,100),Sz(640,480)))
                        OS().windowFromHwnd(source).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED))
                    withPoolHeld(fun () -> onGroup(fun group -> group.tabActivate(Tab target,false)))
                    waitOperation()
                    check (OS().windowFromHwnd(target).isMaximized) "Selecting a tab before the source's maximize event lost its native state"
                    onHelper(fun () -> for hwnd in handles |> List.take count do OS().windowFromHwnd(hwnd).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    onGroup(fun group -> applyPlacement group ShowWindowCommands.SW_SHOWNORMAL)
                    waitOperation()
                    let source,target = onGroup(fun group -> group.topWindow,group.zorder.value.tail.head)
                    onHelper(fun () ->
                        (forms |> List.find(fun form -> form.Handle=source)).Pinned <- false
                        OS().windowFromHwnd(source).move(Rect(Pt(100,100),Sz(640,480)))
                        OS().windowFromHwnd(source).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
                        OS().windowFromHwnd(source).bringToTop())
                    withPoolHeld(fun () -> onGroup(fun group ->
                        invoke "handleWindowEvent" group [|box source;box WinEvent.EVENT_SYSTEM_FOREGROUND|] |> ignore
                        check (group.topWindow=source) "Foreground placement probe changed its source"
                        group.tabActivate(Tab target,false)))
                    waitOperation()
                    check (OS().windowFromHwnd(target).isMaximized) "Foreground sampled a maximize without passing it to the next tab"
                    // Restore completion can observe the next maximize before its location event.
                    onHelper(fun () -> for hwnd in handles |> List.take count do OS().windowFromHwnd(hwnd).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    onGroup(fun group -> applyPlacement group ShowWindowCommands.SW_SHOWNORMAL)
                    waitOperation()
                    let source,target = onGroup(fun group -> group.topWindow,group.zorder.value.tail.head)
                    withPoolHeld(fun () -> onGroup(fun group ->
                        OS().windowFromHwnd(source).move(Rect(Pt(100,100),Sz(640,480)))
                        OS().windowFromHwnd(source).showWindow(ShowWindowCommands.SW_SHOWMAXIMIZED)
                        OS().windowFromHwnd(source).bringToTop()
                        check (group.topWindow=source && OS().windowFromHwnd(source).isMaximized && not(OS().windowFromHwnd(target).isMaximized))
                              (sprintf "Restore completion probe: top/source %A/%A, source/target maximized %b/%b" group.topWindow source (OS().windowFromHwnd(source).isMaximized) (OS().windowFromHwnd(target).isMaximized))
                        let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="reconcileMinimizeState")
                        field.SetValue(group,box true)
                        invoke "finishPlacementReconciliation" group [||] |> ignore
                        check (group.topWindow=source) "Restore completion probe changed its source"
                        group.tabActivate(Tab target,false)))
                    waitOperation()
                    check (OS().windowFromHwnd(target).isMaximized) "Restore completion sampled a new maximize without passing it to the next tab"
                    onHelper(fun () -> for form in forms |> List.take count do form.Pinned <- true)
                    onHelper(fun () -> for hwnd in handles |> List.take count do OS().windowFromHwnd(hwnd).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    onGroup(fun group -> applyPlacement group ShowWindowCommands.SW_SHOWNORMAL)
                    waitOperation()
                if count=5 then
                    samples "5tabs-selection-info-responsive" 30 (fun group index ->
                        invoke "setTabInfo" group [|box handles.[index%5]|] |> ignore)
                    onHelper(fun () -> forms.Head.IconDelay <- 50)
                    try
                        samples "5tabs-selection-info-one-50ms-icon-handler" 3 (fun group _ ->
                            invoke "setTabInfo" group [|box handles.Head|] |> ignore)
                    finally onHelper(fun () -> forms.Head.IconDelay <- 0)
                    // Closing hides the active tab before discovery removes it, and Windows then
                    // activates the previously used tab. The successor is selected right away.
                    let field name = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name=name)
                    let added = handles.[4]
                    onGroup(fun group -> (field "lastActiveTab").SetValue(group,box (Some added)))
                    onHelper(fun () -> OS().windowFromHwnd(added).hide())
                    onGroup(fun group ->
                        let order = group.lorder.list
                        let expected = (TabNavigation.neighbour order added).Value
                        let other = order |> List.find(fun hwnd -> hwnd<>added && hwnd<>expected)
                        OS().windowFromHwnd(other).bringToTop()
                        // As if Windows had activated that previously used tab.
                        invoke "followClosedTab" group [|box other|] |> ignore
                        let top = (invoke "inZorder" group [|box group.windows.items|] :?> List2<IntPtr>).list |> List.find((<>) added)
                        check (top=expected) "Closing the active tab did not select its successor"
                        // Activation of a test window may be refused; only an activation that
                        // happened marks the close as followed, otherwise removal retries.
                        let activated = OS().foreground.hwnd=expected
                        check ((field "followedClose").GetValue(group) :?> (IntPtr*IntPtr) option=(if activated then Some(added,expected) else None)) "A refused activation was treated as a followed close, or a successful one was not"
                        // Removal keeps the selected successor active even while Windows still
                        // shows the tab it activated itself.
                        (field "followedClose").SetValue(group,box (Some(added,expected)))
                        group.removeWindow added
                        check ((field "followedClose").GetValue(group) :?> (IntPtr*IntPtr) option=None) "Removing a closed tab kept its marker"
                        check ((field "lastActiveTab").GetValue(group) :?> IntPtr option=Some expected) "Removing a closed tab made the tab Windows activated current instead of its successor")
                    onHelper(fun () -> OS().windowFromHwnd(added).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    onGroup(fun group -> group.addWindow(added,false))
                    pumpUntil(fun () -> onGroup(fun group -> group.windows.contains added))
                    // Notepad and Explorer activate the previously used tab before hiding the one they
                    // close. That foreground change must not make the closing tab look merely left.
                    onGroup(fun group ->
                        let order = group.lorder.list
                        // A test window may hold the real foreground, which a foreground event defers to.
                        let current = OS().foreground.hwnd
                        let other = if current<>added && List.contains current order then current else order |> List.find((<>) added)
                        (field "lastActiveTab").SetValue(group,box (Some added))
                        group.foreground <- other
                        check ((field "lastActiveTab").GetValue(group) :?> IntPtr option=Some other) "Activating another tab while the old one was open did not select it")
                    onHelper(fun () -> OS().windowFromHwnd(added).hide())
                    // Chromium browsers hide the window they close and destroy it a moment later, and a
                    // successor activated in between was undone at the destruction: a hidden tab whose
                    // window still exists keeps its place until the window goes or the grace has passed.
                    let top (group:WindowGroup) = (invoke "inZorder" group [|box group.windows.items|] :?> List2<IntPtr>).list |> List.find((<>) added)
                    let closeTimer group = (field "hiddenCloseTimer").GetValue(group) :?> System.Windows.Forms.Timer
                    let expected,shown =
                        onGroup(fun group ->
                            let opener = (field "opener").GetValue(group) :?> (IntPtr*IntPtr) option
                            let expected = (TabNavigation.successor group.lorder.list (fun hwnd -> hwnd<>added) added opener).Value
                            // As if Windows had brought up another tab at the hide.
                            let shown = group.lorder.list |> List.find(fun hwnd -> hwnd<>added && hwnd<>expected)
                            OS().windowFromHwnd(shown).bringToTop()
                            invoke "handleWindowEvent" group [|box added; box WinEvent.EVENT_OBJECT_HIDE|] |> ignore
                            check ((field "lastActiveTab").GetValue(group) :?> IntPtr option=Some added) "A tab hidden right after losing the foreground was not treated as closing"
                            invoke "followClosedTab" group [|box shown|] |> ignore
                            check (top group=shown && (field "followedClose").GetValue(group) :?> (IntPtr*IntPtr) option=None) "A hidden tab's successor was selected before its window was destroyed"
                            check (closeTimer group).Enabled "A hidden tab whose window stayed was left without its successor"
                            expected,shown)
                    pumpUntil(fun () -> onGroup(fun group -> not (closeTimer group).Enabled))
                    onGroup(fun group ->
                        // Past the grace the successor is selected; the real foreground may be outside
                        // the test's windows, so the tab Windows showed stands in for it.
                        invoke "followClosedTab" group [|box shown|] |> ignore
                        check (top group=expected) "A hidden tab whose app kept its window never had its successor selected"
                        group.removeWindow added)
                    onHelper(fun () -> OS().windowFromHwnd(added).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    // Discovery lets a hidden tab go, often before the browser has destroyed its window.
                    // The tab after it waits for the window there too, or it lost the foreground again.
                    let settling group = (field "settlingSuccessor").GetValue(group) :?> (IntPtr*IntPtr*bool) option
                    onGroup(fun group -> group.addWindow(added,false))
                    pumpUntil(fun () -> onGroup(fun group -> group.windows.contains added))
                    onHelper(fun () -> OS().windowFromHwnd(added).hide())
                    let expected =
                        onGroup(fun group ->
                            let opener = (field "opener").GetValue(group) :?> (IntPtr*IntPtr) option
                            let expected = (TabNavigation.successor group.lorder.list (fun hwnd -> hwnd<>added) added opener).Value
                            let shown = group.lorder.list |> List.find(fun hwnd -> hwnd<>added && hwnd<>expected)
                            OS().windowFromHwnd(shown).bringToTop()
                            // As if the foreground had just left the closing tab for the window Windows chose.
                            let now = (field "transitionClock").GetValue(group) :?> Stopwatch
                            (field "lastActiveTab").SetValue(group,box (Some added))
                            (field "leftGroup").SetValue(group,box (Some(added,now.ElapsedMilliseconds)))
                            invoke "handleWindowEvent" group [|box added; box WinEvent.EVENT_OBJECT_HIDE|] |> ignore
                            group.removeWindow added
                            check (top group=shown) "A tab let go before its hidden window was destroyed brought up its successor at once"
                            check (settling group |> Option.map(fun (closed,target,_) -> closed,target)=Some(added,expected)) "A tab let go before its hidden window was destroyed kept no successor"
                            expected)
                    pumpUntil(fun () -> onGroup(fun group -> (settling group).IsNone))
                    onGroup(fun group -> check (top group=expected) "A tab let go before its hidden window was destroyed never had its successor brought up")
                    onHelper(fun () -> OS().windowFromHwnd(added).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                    // Minimizing the active tab makes Windows activate another tab before the group
                    // minimizes that one too. Neither activation is a selection: a window opened
                    // into the minimized group must still have the minimized tab as its opener.
                    let order = onGroup(fun group -> group.lorder.list)
                    let active = order.[3]
                    let other = order.[2]
                    let lastActive group = (field "lastActiveTab").GetValue(group) :?> IntPtr option
                    onGroup(fun group ->
                        // As if Windows had just moved the foreground from the active tab to another.
                        let now = (field "transitionClock").GetValue(group) :?> Stopwatch
                        (field "lastActiveTab").SetValue(group,box (Some other))
                        (field "leftTab").SetValue(group,box (Some(active,other,now.ElapsedMilliseconds))))
                    onHelper(fun () -> OS().windowFromHwnd(active).showWindow(ShowWindowCommands.SW_SHOWMINNOACTIVE))
                    pumpUntil(fun () -> OS().windowFromHwnd(active).isMinimized)
                    onGroup(fun group ->
                        invoke "handleWindowEvent" group [|box active; box WinEvent.EVENT_SYSTEM_MINIMIZESTART|] |> ignore
                        check (lastActive group=Some active) "Minimizing the active tab made the tab Windows activated meanwhile current"
                        group.foreground <- other
                        check (lastActive group=Some active) "A tab activated while its group minimized became current")
                    pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
                    onGroup(fun group -> group.restoreAll())
                    pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle) && order |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized)))
            // Controlled latency in an application's synchronous positioning handler.
            onHelper(fun () -> forms.[1].Delay <- 50)
            samples "20tabs-move-one-50ms-handler" 5 (fun group index ->
                let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                let cell = field.GetValue(group)
                let target = Rect(Pt(-20000+index%2*10,-20000),Sz(640,480))
                let value = Some(target,OS().windowFromHwnd(handles.Head).placement,target)
                cell.GetType().GetMethod("set").Invoke(cell,[|box value|]) |> ignore
                invoke "updatePlacements" group [||] |> ignore)
            onHelper(fun () -> forms.[1].Delay <- 0)
            onGroup(fun group ->
                let location = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="pendingLocations")
                let pending = location.GetValue(group) :?> Collections.Generic.HashSet<IntPtr>
                for _ in 1..100 do group.main(group.topWindow,WinEvent.EVENT_OBJECT_LOCATIONCHANGE)
                check (pending.Count=1) "Repeated native location events were not merged")
            onGroup(fun group ->
                let location = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="pendingLocations")
                check ((location.GetValue(group) :?> Collections.Generic.HashSet<IntPtr>).Count=0) "Processed location event remained queued")

            let menu,closeTexts,closeAllOf =
                // The tab menu as the decorator builds it on a right click.
                let menu hwnd = onGroup(fun group ->
                    let decorator = typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                                    |> fun field -> field.GetValue(group.ts)
                    let images = ResizeArray<Img>()
                    try
                        let items = decorator.GetType().GetMethod("contextMenu",flags).Invoke(decorator,[|box hwnd|]) :?> List2<ContextMenuItem>
                        match items.list |> List.skipWhile(function CmiDeferred(name,_) -> name<>Localization.tr Strings.Commands.moveTabToGroup.caption | _ -> true) with
                        | CmiDeferred _ :: CmiRegular save :: CmiRegular pin :: CmiRegular top :: CmiRegular border :: CmiPopUp behavior :: CmiSeparator :: _ ->
                            check (save.text=Localization.tr Strings.GroupTemplates.saveFromGroup &&
                                   top.text=Localization.tr Strings.TabMenu.groupTopmost &&
                                   border.text=Localization.tr Strings.TabMenu.borderEdit &&
                                   behavior.text=Localization.tr Strings.TabMenu.windowBehavior &&
                                   List.contains pin.text [Localization.tr Strings.Commands.pinTab.caption;Localization.tr Strings.Commands.unpinTab.caption])
                                  "Tab group actions are out of order"
                        | _ -> failwith "Tab group actions must stay together"
                        items.list |> List.choose(function CmiRegular item -> Some item | _ -> None)
                    finally for image in images do image.bitmap.Dispose())
                let menuTexts hwnd = menu hwnd |> List.map(fun item -> item.text)
                // The commands under a submenu of the tab menu, by the submenu's name.
                let popupItems (name:LocalizedText) hwnd = onGroup(fun group ->
                    let decorator = typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                                    |> fun field -> field.GetValue(group.ts)
                    let images = ResizeArray<Img>()
                    try
                        let items = decorator.GetType().GetMethod("contextMenu",flags).Invoke(decorator,[|box hwnd|]) :?> List2<ContextMenuItem>
                        items.list |> List.pick(function
                            | CmiDeferred(text,load) when text=Localization.tr name ->
                                let count = images.Count
                                let children = load images
                                if name=Strings.TabMenu.tabIcon then
                                    let previews = children |> List.choose(function
                                        | CmiRegular item when SettingsCatalog.tabIconLayouts |> List.exists(fun (_,label) -> item.text=tr label) -> Some item
                                        | _ -> None)
                                    check (images.Count=count+3 && previews.Length=3) "Only the three layout previews should load on opening the icon menu"
                                    check (previews |> List.forall(fun item ->
                                        List.contains MenuItemFlags.inlineImage item.flags.list &&
                                        Option.exists (fun (image:Img) -> image.width=image.height) item.image))
                                          "Layout previews should start at the label column"
                                    check (previews |> List.filter(fun item -> List.contains MenuFlags.MF_CHECKED item.flags.list) |> List.length = 1)
                                          "The icon menu needs a separate tick beside one preview"
                                    for text,keepOpen in [Strings.TabMenu.websiteIcons,false;Strings.TabMenu.chooseEmoji,false;Strings.TabMenu.chooseTabIconFile,true] do
                                        check (children |> List.exists(function
                                            | CmiRegular item when item.text=tr text -> (List.contains MenuItemFlags.staysOpen item.flags.list)=keepOpen
                                            | _ -> false)) (sprintf "Unexpected menu lifetime for %s" (tr text))
                                    check (children |> List.exists(function CmiRegular item -> item.text=tr Strings.TabMenu.chooseEmoji | _ -> false))
                                          "The emoji picker is not a direct icon menu action"
                                    check (children |> List.exists(function CmiDeferred(label,_) -> label=tr Strings.TabMenu.systemTabIcons | _ -> false))
                                          "The Windows icon category did not defer loading its previews"
                                Some children
                            | CmiPopUp popup when popup.text=Localization.tr name && name<>Strings.TabMenu.tabIcon -> Some popup.items.list
                            | _ -> None)
                        |> List.choose(function CmiRegular item -> Some item | _ -> None)
                    finally for image in images do image.bitmap.Dispose())
                let checkGlobal caption expected =
                    let label = tr (Strings.TabMenu.useGlobalValue expected)
                    check (popupItems caption handles.Head |> List.exists(fun item -> item.text=label))
                          (sprintf "Missing global value %s in %s" label (tr caption))
                checkGlobal Strings.Settings.tabPosition.caption Strings.TabMenu.top
                checkGlobal Strings.Settings.tabAlignment.caption Strings.Common.center
                checkGlobal Strings.Settings.autoHide.caption Strings.Common.never
                onGroup(fun group -> group.run(SetAutoHide "Always"))
                api.setValue("autoHideMode",box "Maximized")
                checkGlobal Strings.Settings.autoHide.caption Strings.Common.whenMaximized
                api.setValue("autoHideMode",box "Never")
                onGroup(fun group -> group.run UseGlobalAutoHide)
                let closeItems hwnd = popupItems Strings.TabMenu.close hwnd
                let closeTexts hwnd = closeItems hwnd |> List.map(fun item -> item.text)
                let closeAllOf hwnd = Localization.tr (Strings.TabMenu.closeAllOf (OS().windowFromHwnd(hwnd).pid.exeName))
                let alone = menuTexts handles.Head
                let rename = Localization.tr Strings.TabMenu.renameTab
                for key,suffix in [Keys.F2,"\tF2"; Keys.Control ||| Keys.F2,"\tCtrl+F2"; Keys.None,""] do
                    renameKey <- SettingsShortcut.encode key
                    check (List.contains (rename + suffix) (menuTexts handles.Head)) "Rename did not reflect the current shortcut"
                check (List.head alone = Localization.tr Strings.TabMenu.newTab + "\tCtrl+Alt+N") "The tab menu does not start with New tab and its shortcut"
                // The current tab is a direct action; bulk close operations stay in their submenu.
                let closeTabText = Localization.tr Strings.Settings.closeTab.caption + "\tCtrl+Alt+W"
                check (List.contains closeTabText alone && not(List.contains closeTabText (closeTexts handles.Head))) "Close tab was not moved to the top level with its shortcut"
                check (List.head (closeTexts handles.Head)=Localization.tr Strings.TabMenu.closeOthers) "Bulk close menu does not start with Close others"
                checkEmojiPicker (fun icon -> pickerIcon <- icon)
                checkEmojiLanguages()
                // Inactive-tab right-click targets that tab until a tab switch occurs.
                do
                    let activeTab = onGroup(fun group -> group.topWindow)
                    let inactiveTab = onGroup(fun group -> group.windows.items.list |> List.find((<>) activeTab))
                    let layoutItem hwnd text =
                        popupItems Strings.TabMenu.tabIcon hwnd |> List.find(fun item -> item.text=Localization.tr text)
                    let isChecked hwnd text = (layoutItem hwnd text).flags.list |> List.contains MenuFlags.MF_CHECKED
                    let reverse = layoutItem inactiveTab Strings.TabMenu.originalMain
                    onGroup(fun _ -> reverse.click())
                    check (isChecked inactiveTab Strings.TabMenu.originalMain && not(isChecked inactiveTab Strings.TabMenu.customMain)
                           && isChecked activeTab Strings.TabMenu.customMain) "Icon layout checks did not follow the right-clicked tab"
                    let prevPicker = Services.tryGet<IEmojiPicker>()
                    let mutable captured = None
                    Services.register<IEmojiPicker>({ new IEmojiPicker with
                        member _.Choose(_,apply,tabs) = captured <- Some(apply,tabs) })
                    try
                        let chooseItem = popupItems Strings.TabMenu.tabIcon inactiveTab |> List.find(fun item -> item.text=Localization.tr Strings.TabMenu.chooseEmoji)
                        chooseItem.click()
                        match captured with
                        | Some(apply,Some order) ->
                            use _sub = order.changed.Subscribe ignore
                            check (order.value.head=inactiveTab) "Inactive tab emoji picker did not start on the right-clicked tab"
                            onGroup(fun _ -> apply "🚀")
                            check (iconTarget=inactiveTab) "Emoji pick on an inactive tab went to the foreground tab"
                            onGroup(fun group ->
                                group.tabActivate(Tab inactiveTab,false)
                                group.tabActivate(Tab activeTab,false))
                            check (order.value.head=activeTab) "Switching tabs did not retarget the open emoji picker"
                            onGroup(fun _ -> apply "🎉")
                            check (iconTarget=activeTab) "Emoji pick after switching tabs did not follow the newly active tab"
                        | _ -> failwith "Choose emoji did not open IEmojiPicker with tab tracking"
                    finally
                        prevPicker |> Option.iter Services.register<IEmojiPicker>
                // Bottom-docked tabLayout preserves normal (outside=TabDown) and inside (TabUp) alignments.
                let wasDock,wasNormal,wasInside =
                    onGroup(fun group -> group.ts.dock,group.ts.getAlignment TabUp,group.ts.getAlignment TabDown)
                let mutable reported : TitleBarGrip option = None
                try
                    onGroup(fun group ->
                        group.ts.dock <- TabDockBottom
                        group.ts.setAlignment(TabDown,TabLeft)
                        group.ts.setAlignment(TabUp,TabRight)
                        let saved = group.tabLayout
                        check (saved.normalAlignment=TabLeft && saved.insideAlignment=TabRight)
                              "Bottom-docked tabLayout swapped normal and inside alignments"
                        group.ts.setAlignment(TabDown,TabCenter)
                        group.ts.setAlignment(TabUp,TabCenter)
                        group.applyTabLayout saved
                        check (group.ts.getAlignment TabDown=TabLeft && group.ts.getAlignment TabUp=TabRight)
                              "Bottom-docked applyTabLayout swapped normal and inside alignments"
                        let decorator = typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                                        |> fun field -> field.GetValue(group.ts) :?> ITitleBarDropTarget
                        decorator.tabInfos(false,group.topWindow,fun (_,middle) ->
                            reported <- middle
                            Thread.MemoryBarrier()))
                    pumpUntil(fun () -> Thread.MemoryBarrier(); reported.IsSome)
                    check (reported |> Option.exists(fun grip -> grip.fromBottom)) "Bottom-docked tabInfos did not anchor relative to bottom edge"
                finally
                    onGroup(fun group ->
                        group.ts.dock <- wasDock
                        group.ts.setAlignment(TabUp,wasNormal)
                        group.ts.setAlignment(TabDown,wasInside))
                let restoreIcon = popupItems Strings.TabMenu.tabIcon handles.Head |> List.find(fun item -> item.text=Localization.tr Strings.TabMenu.restoreTabIcon)
                check (not(List.contains MenuFlags.MF_CHECKED restoreIcon.flags.list)) "Restore icon is marked as a selected state"
                check (not(List.contains (Localization.tr Strings.TabMenu.chooseTabIconFile) alone)) "The icon file picker leaked into the top-level menu"
                // Split view starts with the clicked tab's neighbour, needing no choice; it is
                // greyed only for a tab with no other tab to take.
                let splitFirst hwnd = onGroup(fun group ->
                    let decorator = typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                                    |> fun field -> field.GetValue(group.ts)
                    let images = ResizeArray<Img>()
                    try
                        let items = decorator.GetType().GetMethod("contextMenu",flags).Invoke(decorator,[|box hwnd|]) :?> List2<ContextMenuItem>
                        items.list |> List.pick(function CmiPopUp popup when popup.text=Localization.tr Strings.TabMenu.split -> Some popup.items.list | _ -> None)
                        |> List.head |> function CmiRegular item -> item | _ -> failwith "Split view does not start with a command"
                    finally for image in images do image.bitmap.Dispose())
                check (let item = splitFirst handles.Head in
                       item.text.StartsWith(Localization.tr Strings.Commands.splitWithNext.caption) && not (List.contains MenuFlags.MF_GRAYED item.flags.list))
                      "Split view does not start with Split with the next tab, or greys it out beside another tab"
                check (onGroup(fun group -> group.splitPartner handles.Head=Some handles.[1] && group.splitPartner (List.last handles)=Some handles.[handles.Length-2]))
                      "The tab's split partner is not the next tab, or the one before for the last tab"
                // Icons only is one switch under one name, ticked while it is on.
                let iconsOnlyTicked() =
                    menu handles.Head |> List.tryFind(fun item -> item.text=Localization.tr Strings.TabMenu.showIconsOnly)
                    |> Option.map(fun item -> item.flags.list |> List.exists(fun flag -> flag &&& MenuFlags.MF_CHECKED<>0))
                check (iconsOnlyTicked()=Some false) "Show icons only is missing or ticked while the titles show"
                onGroup(fun group -> group.isIconOnly <- true)
                check (iconsOnlyTicked()=Some true) "Show icons only changed its name or is not ticked while on"
                onGroup(fun group -> group.isIconOnly <- false)
                (List.head (menu handles.[1])).click()
                check (newTabRequests.ToArray() = [|handles.[1]|]) "New tab did not start the program of the tab it was opened from"
                // Renaming edits the name in place: a field in the tab's own colours and font, inside the tab.
                let renameBox() = Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(function :? Bemo.Win32.Forms.FloatingTextBox as box -> Some box | _ -> None)
                onGroup(fun group ->
                    let decorator = typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                                    |> fun field -> field.GetValue(group.ts)
                    decorator.GetType().GetMethod("beginRename").Invoke(decorator,[|box handles.Head|]) |> ignore
                    let form = renameBox() |> Option.get
                    let text = form.textBox
                    let strip = group.ts.bounds
                    check (form.Text=tr Strings.Commands.renameTab.caption && text.AccessibleName=form.Text &&
                           text.AccessibleDescription=tr Strings.Commands.renameTab.description)
                          "The rename box did not expose its translated action and instructions"
                    check (form.Top>=strip.y && form.Bottom<=strip.y+strip.size.height) "The rename field reaches outside the tab"
                    check (text.Text=group.tabName handles.Head && text.SelectionLength=text.Text.Length) "The rename field does not start with the whole name selected"
                    // The whole name shows, however long: the field widens past the tab, within the strip.
                    let longName = "Quarterly report draft - shared with the design team"
                    text.Text <- longName
                    text.SelectAll()
                    let needed = TextRenderer.MeasureText(longName,text.Font,Size.Empty,TextFormatFlags.NoPadding).Width
                    check (text.Width>=needed || form.Width=strip.size.width) "The rename field does not widen to show the whole name"
                    check (form.Left>=strip.x && form.Right<=strip.x+strip.size.width) "The rename field runs off the tab strip")
                onGroup(fun group ->
                    renameBox() |> Option.iter(fun form -> form.textBox.Text <- "Renamed"; form.Close()))
                pumpUntil(fun () -> onGroup(fun group -> renameBox().IsNone && not (group.bb.read("renamingTab",true))))
                check (not (onGroup(fun group -> group.isRenamed handles.Head))) "Leaving the rename field without Enter renamed the tab"
                // Enter keeps a new name; the name as it was, or the window's own, leaves the tab unrenamed.
                let renameWith (typed:string option) =
                    onGroup(fun group ->
                        let decorator = typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                                        |> fun field -> field.GetValue(group.ts)
                        decorator.GetType().GetMethod("beginRename").Invoke(decorator,[|box handles.Head|]) |> ignore
                        let form = renameBox() |> Option.get
                        typed |> Option.iter(fun typed -> form.textBox.Text <- typed)
                        typeof<TextBox>.GetMethod("OnKeyPress",flags).Invoke(form.textBox,[|box(KeyPressEventArgs(char Keys.Enter))|]) |> ignore)
                    pumpUntil(fun () -> onGroup(fun _ -> renameBox().IsNone))
                    onGroup(fun group -> group.isRenamed handles.Head,group.tabName handles.Head)
                check (renameWith None = (false,onGroup(fun group -> group.windowName handles.Head))) "Enter on the name as it was marks the tab renamed"
                check (renameWith (Some "Notes") = (true,"Notes")) "Enter on a new name does not rename the tab"
                check (renameWith None = (true,"Notes")) "Enter on a renamed tab's own name changes it"
                check (renameWith (Some (onGroup(fun group -> group.windowName handles.Head))) |> fst |> not) "Typing the window's own name keeps the tab renamed"
                check (renameWith (Some "") |> fst |> not) "An empty name keeps the tab renamed"
                check (List.last (closeTexts handles.Head) = Localization.tr Strings.TabMenu.closeAll) "The Close submenu does not end with Close all"
                // Close tabs to the right follows Close others; greyed for the last tab, which has none after it.
                let closeToRight = Localization.tr Strings.TabMenu.closeToRight
                let closeAfter hwnd = closeItems hwnd |> List.find(fun item -> item.text=closeToRight)
                let closing = closeTexts handles.Head
                check (List.findIndex ((=) closeToRight) closing = List.findIndex ((=) (Localization.tr Strings.TabMenu.closeOthers)) closing+1) "Close tabs to the right does not follow Close others"
                check (not (List.contains MenuFlags.MF_GRAYED (closeAfter handles.Head).flags.list)) "Close tabs to the right is greyed for a tab with tabs after it"
                check (List.contains MenuFlags.MF_GRAYED (closeAfter (List.last handles)).flags.list) "Close tabs to the right is not greyed for the last tab"
                // Remember color for this group sits in the colour menu after the app's: greyed with
                // nothing to keep, ticked while the group keeps a colour, and chosen again forgets it.
                let colorItems hwnd = popupItems Strings.Settings.tabColors hwnd
                // The picker and title prompt need the menu out of the way. Inline choices keep it open.
                let stays (item:CmiRegular) = List.contains MenuItemFlags.staysOpen item.flags.list
                let closes = [tr Strings.Settings.customTabColor; tr Strings.Settings.rememberTitlePartColor; tr Strings.Settings.clearTabColor; tr Strings.Settings.manageTitleColors]
                check ((colorItems handles.Head |> List.last).text=tr Strings.Settings.manageTitleColors) "Missing rule manager at the bottom of Tab color"
                for item in colorItems handles.Head do
                    check (stays item <> List.contains item.text closes) (sprintf "Unexpected menu lifetime for %s" item.text)
                let groupColorItem hwnd = colorItems hwnd |> List.find(fun item -> item.text=Localization.tr Strings.Settings.rememberGroupColor)
                let ticked (item:CmiRegular) = item.flags.list |> List.exists(fun flag -> flag &&& MenuFlags.MF_CHECKED<>0)
                let previousTitle = onHelper(fun () -> forms.Head.Text)
                let previousRules = api.getValue "tabTitleColors"
                try
                    onHelper(fun () -> forms.Head.Text <- "Draft - R&D - Editor")
                    let path = OS().windowFromHwnd(handles.Head).pid.processPath
                    let rules = TitleColors.setPart [] path "R&D" (Some(PaletteColor 2))
                    api.setValue("tabTitleColors",box rules)
                    let saved = colorItems handles.Head |> List.find(fun item -> item.text.Contains "R&&D")
                    check (ticked saved && stays saved && not (saved.text.Contains "Draft"))
                          "The checked menu item should show the saved text and keep the menu open when unchecked"
                    onGroup(fun _ -> saved.click())
                    check (colorItems handles.Head |> List.exists(fun item ->
                               item.text=tr Strings.Settings.rememberTitlePartColor && not (ticked item) && not (stays item)))
                          "Forgetting a partial title did not restore the prompt action"
                finally
                    api.setValue("tabTitleColors",previousRules)
                    onHelper(fun () -> forms.Head.Text <- previousTitle)
                let texts = colorItems handles.Head |> List.map(fun item -> item.text)
                check (List.findIndex ((=) (Localization.tr Strings.Settings.rememberGroupColor)) texts = List.findIndex ((=) (Localization.tr Strings.Settings.rememberTabColor)) texts+1)
                      "Remember color for this group does not follow Remember color for this app"
                check (List.contains MenuFlags.MF_GRAYED (groupColorItem handles.Head).flags.list && not (ticked (groupColorItem handles.Head)))
                      "Remember color for this group is offered, or ticked, with no colour to keep"
                groupColor.Value <- Some(PaletteColor 1)
                check (ticked (groupColorItem handles.Head) && not (List.contains MenuFlags.MF_GRAYED (groupColorItem handles.Head).flags.list))
                      "Remember color for this group is not ticked while the group keeps a colour"
                (groupColorItem handles.Head).click()
                check groupColor.Value.IsNone "Remember color for this group chosen again did not forget the group's colour"
                check (not (List.contains (closeAllOf handles.Head) (closeTexts handles.Head))) "A group of one program offers closing that program's windows"
                menu,closeTexts,closeAllOf

            // Same-process GetWindowText itself sends WM_GETTEXT synchronously.
            // Use a foreign process to model ordinary desktop application tabs.
            let options = ProcessStartInfo(Path.Combine(__SOURCE_DIRECTORY__,"Debug","PrintWindowHelper.exe"))
            options.UseShellExecute <- false
            options.CreateNoWindow <- true
            options.RedirectStandardOutput <- true
            options.RedirectStandardError <- true
            let gateName = "WindowTabs-Position-" + Guid.NewGuid().ToString("N")
            use resumePosition = new EventWaitHandle(false,EventResetMode.ManualReset,gateName)
            options.EnvironmentVariables.["WINDOWTABS_POSITION_GATE"] <- gateName
            use foreign = Process.Start(options)
            let output = Collections.Concurrent.ConcurrentQueue<string>()
            foreign.OutputDataReceived.Add(fun args -> if not(isNull args.Data) then output.Enqueue(args.Data))
            foreign.ErrorDataReceived.Add(fun args -> if not(isNull args.Data) then output.Enqueue(args.Data))
            foreign.BeginOutputReadLine()
            foreign.BeginErrorReadLine()
            let mutable foreignHwnd = IntPtr.Zero
            try
                pumpUntil(fun () ->
                    output.ToArray() |> Array.tryFind(fun line -> line.StartsWith("PROBE_HWND="))
                    |> Option.iter(fun line -> foreignHwnd <- IntPtr(Int64.Parse(line.Substring(11))))
                    foreignHwnd<>IntPtr.Zero || foreign.HasExited)
                check (foreignHwnd<>IntPtr.Zero) "Foreign icon helper did not start"
                (info :> IGroup).addWindow(foreignHwnd,false)
                pumpUntil(fun () -> onGroup(fun group ->
                    group.windows.contains(foreignHwnd) &&
                    not(obj.ReferenceEquals(group.ts.tabInfo(Tab(foreignHwnd)).iconSmall,SystemIcons.Application))))
                check (List.contains (closeAllOf handles.Head) (closeTexts handles.Head)) "A mixed group does not offer closing one program's windows"
                check (List.contains (closeAllOf foreignHwnd) (closeTexts foreignHwnd)) "The foreign tab's menu does not name its own program"
                // A dragged tab joins the row well past its last tab, about a tab's width, so a tab
                // let go just past the end joins rather than splits; across the row the margin is small.
                do
                    let nearTabs (pt:Pt) = onGroup(fun group ->
                        let decorator = typeof<TabStrip>.GetFields(flags) |> Array.find(fun field -> field.FieldType=typeof<ITabStripMonitor>)
                                        |> fun field -> field.GetValue(group.ts)
                        decorator.GetType().GetMethod("nearTabs",flags).Invoke(decorator,[|box pt|]) :?> IntPtr option)
                    let rects = onGroup(fun group ->
                        let strip = OS().windowFromHwnd(group.ts.hwnd)
                        group.ts.tabSprites.list |> List.map(fun (location:Pt,sprite) -> Rect(strip.ptToScreen(location),sprite.size)))
                    let right = rects |> List.map(fun r -> r.right) |> List.max
                    let top,bottom = rects |> List.map(fun r -> r.top) |> List.min,rects |> List.map(fun r -> r.bottom) |> List.max
                    let middle = (top+bottom)/2
                    check ((nearTabs (Pt(right+Dpi.scale 60,middle))).IsSome) "A tab just past the end of the row is not taken in"
                    check ((nearTabs (Pt(right+Dpi.scale (DragRouting.stripReach+10),middle))).IsNone) "A tab well past the end of the row is still taken in"
                    check ((nearTabs (Pt(right+Dpi.scale 60,bottom+Dpi.scale (DragRouting.stripMargin+10)))).IsNone) "A tab below the row is taken in"
                // Sorting puts each program's tabs together in title order, and is then greyed out.
                do
                    let sortItem() = menu handles.Head |> List.find(fun item -> item.text=Localization.tr Strings.TabMenu.sortTabs)
                    let greyed() = (sortItem()).flags.list |> List.contains MenuFlags.MF_GRAYED
                    let compare = StringComparer.CurrentCultureIgnoreCase
                    let app hwnd = OS().windowFromHwnd(hwnd).pid.exeName
                    // The foreign tab at the end its program does not sort to.
                    let before = onGroup(fun group ->
                        let index = if compare.Compare(app foreignHwnd,app handles.Head)>0 then 0 else group.lorder.list.Length-1
                        group.ts.moveTab(Tab(foreignHwnd),index)
                        group.lorder.list)
                    check (not (greyed())) "Sorting is greyed out on a mixed group out of order"
                    let item = sortItem()
                    onGroup(fun _ -> item.click())
                    let after = onGroup(fun group -> group.lorder.list |> List.map(fun hwnd -> hwnd,app hwnd,group.tabName hwnd))
                    let inOrder (_,app,title) (_,nextApp,nextTitle) =
                        match compare.Compare(app,nextApp) with 0 -> compare.Compare(title,nextTitle)<=0 | order -> order<0
                    check (after |> List.pairwise |> List.forall(fun (a,b) -> inOrder a b)) (sprintf "Tabs are not by app, then title: %A" after)
                    check (List.sort (after |> List.map(fun (hwnd,_,_) -> hwnd)) = List.sort before) "Sorting lost or added tabs"
                    check (after |> List.map(fun (hwnd,_,_) -> hwnd) <> before) "Sorting left a foreign tab out of place"
                    check (greyed()) "Sorting stays offered on tabs already in order"
                let iconRequests() = output.ToArray() |> Array.filter((=) "ICON_REQUEST") |> Array.length
                WinUserApi.SendMessage(foreignHwnd,0x804C,IntPtr(80),IntPtr.Zero) |> ignore
                let before = iconRequests()
                let responsesBefore = output.ToArray() |> Array.filter((=) "ICON_RESPONSE") |> Array.length
                onGroup(fun group -> group.shellEvents(foreignHwnd,ShellEvent.HSHELL_REDRAW))
                pumpUntil(fun () -> iconRequests()>before)
                let values = onGroup(fun group ->
                    [for _ in 1..30 do
                        let clock = Stopwatch.StartNew()
                        invoke "setTabInfo" group [|box foreignHwnd|] |> ignore
                        yield clock.Elapsed.TotalMilliseconds] |> List.sort)
                printfn "PERF foreign-busy-selection-cached median=%.3fms p95=%.3fms" values.[15] values.[28]
                check (values.[15]<40.0) "Cached selection still waited for an 80ms foreign icon handler"
                pumpUntil(fun () -> (output.ToArray() |> Array.filter((=) "ICON_RESPONSE") |> Array.length)>=responsesBefore+2)
                samples "foreign-busy-synchronous-icon-control" 3 (fun _ _ ->
                    use icons = WindowIconPair.load(foreignHwnd)
                    ())
                let previous = onGroup(fun group -> group.ts.tabInfo(Tab(foreignHwnd)).iconSmall)
                WinUserApi.SendMessage(foreignHwnd,0x804C,IntPtr.Zero,IntPtr.Zero) |> ignore
                WinUserApi.SendMessage(foreignHwnd,0x804D,IntPtr(1),IntPtr.Zero) |> ignore
                onGroup(fun group -> group.shellEvents(foreignHwnd,ShellEvent.HSHELL_REDRAW))
                pumpUntil(fun () -> onGroup(fun group ->
                    not(obj.ReferenceEquals(previous,group.ts.tabInfo(Tab(foreignHwnd)).iconSmall))))
                // A separate process isolates one slow application from the
                // other helpers' UI pump. Exclude event feedback from direct
                // synchronization timing, as in the earlier native scenes.
                onGroup(fun group ->
                    let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="hookCleanup")
                    let cell = field.GetValue(group)
                    let hooks = cell.GetType().GetProperty("value").GetValue(cell) :?> Map2<IntPtr,IDisposable>
                    hooks.find(foreignHwnd).Dispose()
                    let empty = hooks.add foreignHwnd {new IDisposable with member _.Dispose() = ()}
                    cell.GetType().GetMethod("set").Invoke(cell,[|box empty|]) |> ignore
                    invoke "setZorder" group [|box (List2(handles@[foreignHwnd]))|] |> ignore)
                let normal = OS().windowFromHwnd(handles.Head).placement
                let apply command = onGroup(fun group ->
                    let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                    let cell = field.GetValue(group)
                    let target = Rect(Pt(-20000,-20000),Sz(640,480))
                    let value = Some(target,{normal with showCmd=command},target)
                    cell.GetType().GetMethod("set").Invoke(cell,[|box value|]) |> ignore
                    invoke "updatePlacements" group [||] |> ignore)
                let waitPlacement() = waitOperation()
                let expectedFollowers = List.sort (handles.Tail@[foreignHwnd])
                for delay in [0;50;100] do
                    WinUserApi.SendMessage(foreignHwnd,0x804E,IntPtr(delay),IntPtr.Zero) |> ignore
                    let timings = ResizeArray<float>()
                    let waits = ResizeArray<float>()
                    let requests = ResizeArray<int>()
                    let completions = ResizeArray<float>()
                    for _ in 1..5 do
                        apply ShowWindowCommands.SW_SHOWNORMAL
                        waitPlacement()
                        WinUserApi.SendMessage(foreignHwnd,0x804F,IntPtr.Zero,IntPtr.Zero) |> ignore
                        let mutable queued = -1.0
                        let completion = Stopwatch.StartNew()
                        let duration = onGroup(fun group ->
                            let clock = Stopwatch.StartNew()
                            group.invokeAsync(fun () -> queued <- clock.Elapsed.TotalMilliseconds)
                            let field = typeof<WindowGroup>.GetFields(flags) |> Array.find(fun field -> field.Name="placement")
                            let cell = field.GetValue(group)
                            let target = Rect(Pt(-20000,-20000),Sz(640,480))
                            let value = Some(target,{normal with showCmd=ShowWindowCommands.SW_SHOWMAXIMIZED},target)
                            cell.GetType().GetMethod("set").Invoke(cell,[|box value|]) |> ignore
                            invoke "updatePlacements" group [||] |> ignore
                            clock.Elapsed.TotalMilliseconds)
                        onGroup(fun _ -> ())
                        waitPlacement()
                        completions.Add(completion.Elapsed.TotalMilliseconds)
                        check (queued>=0.0) "Queued group UI marker was lost"
                        let followers = onGroup(fun group -> group.zorder.value.tail.list)
                        let missed = followers |> List.filter(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMaximized))
                        if foreign.HasExited || List.sort followers<>expectedFollowers || not missed.IsEmpty then
                            failwithf "Foreign slow follower did not maximize: delay=%dms helper=%A exited=%b followers=%d not maximized=%A"
                                delay foreignHwnd foreign.HasExited followers.Length missed
                        timings.Add(duration)
                        waits.Add(queued)
                        requests.Add(WinUserApi.SendMessage(foreignHwnd,0x8050,IntPtr.Zero,IntPtr.Zero).ToInt32())
                    let sorted = timings |> Seq.sort |> Seq.toArray
                    let queued = waits |> Seq.sort |> Seq.toArray
                    let complete = completions |> Seq.sort |> Seq.toArray
                    printfn "PERF 21tabs-maximize-foreign-%dms-position dispatch-median=%.3fms queued-ui-median=%.3fms completion-median=%.3fms requests=%A raw-ui-ms=%A" delay sorted.[2] queued.[2] complete.[2] (requests.ToArray()) (waits.ToArray())
                    if delay>0 then check (complete.[2]>=float delay) "Slow placement completion was not measured"
                    if delay=100 then check (queued.[2]<50.0) "An independent 100ms positioning handler still blocked group UI work"
                // Hold the native request until its replacement is queued. The two processes
                // may not both be scheduled within a single simulated 100 ms delay.
                WinUserApi.SendMessage(foreignHwnd,0x804E,IntPtr(100),IntPtr.Zero) |> ignore
                apply ShowWindowCommands.SW_SHOWNORMAL
                waitPlacement()
                WinUserApi.SendMessage(foreignHwnd,0x8051,IntPtr.Zero,IntPtr.Zero) |> ignore
                try
                    apply ShowWindowCommands.SW_SHOWMAXIMIZED
                    pumpUntil(fun () -> output.ToArray() |> Array.contains "POSITION_HELD")
                    check (not(onGroup(fun group -> group.isPlacementIdle))) "A held placement was reported as idle"
                    apply ShowWindowCommands.SW_SHOWNORMAL
                finally resumePosition.Set() |> ignore
                waitPlacement()
                check (not(OS().windowFromHwnd(foreignHwnd).isMaximized)) "Restore was dropped while a maximize call was in flight"
                for _ in 1..10 do
                    apply ShowWindowCommands.SW_SHOWMAXIMIZED
                    apply ShowWindowCommands.SW_SHOWNORMAL
                waitPlacement()
                check (onGroup(fun group -> group.zorder.value.tail.list |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMaximized)))) "Rapid restore left a stale maximized follower"
                for _ in 1..10 do
                    onGroup(fun group -> group.minimizeAll(); group.restoreAll())
                waitPlacement()
                check (handles@[foreignHwnd] |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized))) "Rapid group restore left a minimized window"
                WinUserApi.SendMessage(foreignHwnd,0x804E,IntPtr.Zero,IntPtr.Zero) |> ignore
                apply ShowWindowCommands.SW_SHOWNORMAL
                waitPlacement()
                onGroup(fun group -> group.removeWindow(foreignHwnd))
            finally
                if foreignHwnd<>IntPtr.Zero then
                    onGroup(fun group -> group.removeWindow(foreignHwnd))
                    WinUserApi.PostMessage(foreignHwnd,WindowMessages.WM_CLOSE,IntPtr.Zero,IntPtr.Zero) |> ignore
                if not(foreign.WaitForExit(5000)) then
                    foreign.Kill()
                    foreign.WaitForExit()
                    failwith "Foreign icon helper did not exit"
                foreign.WaitForExit()
                check (foreign.ExitCode=0 && output.ToArray() |> Array.contains "TEST_BODY_COMPLETE") "Foreign icon helper failed during cleanup"
            onGroup(fun group -> group.restoreAll())
            pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
            onGroup(fun group -> group.onEnterMoveSize(); group.onExitMoveSize())
            pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
            check (handles |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).bounds.x < -10000)) "Move helpers escaped the off-screen fixture"
            onGroup(fun group -> group.main(handles.Head,WinEvent.EVENT_SYSTEM_MINIMIZESTART))
            // A dispatcher barrier waits for the explicitly queued stale event.
            onGroup(fun _ -> ())
            check (handles |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized))) "Stale minimize event minimized a restored group"
            onGroup(fun group -> group.minimizeAll())
            pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
            onGroup(fun group -> group.main(handles.Head,WinEvent.EVENT_SYSTEM_MINIMIZEEND))
            onGroup(fun _ -> ())
            check (handles |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMinimized)) "Stale restore event restored a minimized group"
            // A valid event can also arrive before the source's state changes.
            // Hooks are disabled here: only the deferred state reconciliation
            // can restore the other windows when the source later finishes.
            onHelper(fun () -> OS().windowFromHwnd(handles.Head).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
            pumpUntil(fun () -> handles |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized)))
            // Restoring the active tab must keep it stacked in front of followers immediately
            // rather than pushing it to the back via moveToEnd during EVENT_SYSTEM_MINIMIZEEND.
            do
                pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
                let active = onGroup(fun group -> group.zorder.value.head)
                let follower = onGroup(fun group -> group.zorder.value.tail.head)
                onGroup(fun group -> group.minimizeAll())
                pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle) && handles |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMinimized))
                onHelper(fun () ->
                    OS().windowFromHwnd(active).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE)
                    OS().windowFromHwnd(active).raise())
                pumpUntil(fun () -> not(OS().windowFromHwnd(active).isMinimized))
                onGroup(fun group -> group.main(active,WinEvent.EVENT_SYSTEM_MINIMIZEEND))
                onGroup(fun _ -> ())
                check (onGroup(fun group -> group.zorder.value.head)=active)
                    "EVENT_SYSTEM_MINIMIZEEND displaced the restored active tab from group order"
                pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle) && handles |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized)))
                check (OS().windowFromHwnd(active).zorder < OS().windowFromHwnd(follower).zorder)
                    "Restored active tab ended up behind a follower"
                // When a background group restores without taking foreground (e.g. Win+D
                // with another app in front), a follower finishing first must not become active
                // on either EVENT_OBJECT_REORDER or EVENT_SYSTEM_MINIMIZEEND.
                onGroup(fun group -> group.minimizeAll())
                pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle) && handles |> List.forall(fun hwnd -> OS().windowFromHwnd(hwnd).isMinimized))
                onHelper(fun () -> OS().windowFromHwnd(follower).showWindow(ShowWindowCommands.SW_SHOWNOACTIVATE))
                pumpUntil(fun () -> not(OS().windowFromHwnd(follower).isMinimized))
                onGroup(fun group -> group.main(follower,WinEvent.EVENT_OBJECT_REORDER))
                onGroup(fun _ -> ())
                check (onGroup(fun group -> group.zorder.value.head)=active)
                    "EVENT_OBJECT_REORDER during background partial restore displaced the active tab"
                onGroup(fun group -> group.main(follower,WinEvent.EVENT_SYSTEM_MINIMIZEEND))
                onGroup(fun _ -> ())
                check (onGroup(fun group -> group.zorder.value.head)=active)
                    "Background follower restore displaced the active tab"
                pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle) && handles |> List.forall(fun hwnd -> not(OS().windowFromHwnd(hwnd).isMinimized)))
                check (onGroup(fun group -> group.zorder.value.head)=active)
                    "Background follower restore did not preserve the active tab after settling"
            printfn "PASS: grouped order, normal placement, maximize followers, minimize/restore, stale events and controlled slow application. Measurements exclude real input and DWM."
        finally
            onHelper(fun () -> for form in forms do form.Delay <- 0; form.IconDelay <- 0)
            pumpUntil(fun () -> onGroup(fun group -> group.isPlacementIdle))
            let remaining = onGroup(fun group -> group.windows.items.list)
            // Removing twenty visible tabs in one callback includes twenty renders;
            // instrumented pixel loops can exceed a single dispatcher deadline.
            for hwnd in remaining do
                let removal = Stopwatch.StartNew()
                onGroup(fun group -> group.removeWindow hwnd)
                printfn "GROUP_CLEANUP removed=%d elapsed=%.3fms" (hwnd.ToInt64()) removal.Elapsed.TotalMilliseconds
            (info :> IGroup).destroy()
            pumpUntil(fun () -> desktop.retainedGroupCount=0)
            pumpUntil(fun () -> FollowerPlacement.queue.retainedCount=0)
            onHelper(fun () ->
                for form in forms do form.Dispose()
                (dispatcher :> IDisposable).Dispose()
                Application.ExitThread())
    finally Environment.CurrentDirectory <- original
TestInit.run main
