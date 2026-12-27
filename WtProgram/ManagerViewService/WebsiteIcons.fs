namespace Bemo

open System
open System.Drawing
open System.IO
open System.Net
open System.Net.Http
open System.Text
open System.Text.RegularExpressions
open System.Threading

module WebsiteIcons =
    type Artwork = { light:byte[]; dark:byte[] option; direct:bool; original:byte[] option }
    type Choice = Automatic | LightBackground | DarkBackground | DirectImage
    type private Scheme = Light | Dark | Any

    exception BlockedAddress

    // Unspecified addresses can also reach the local machine on some stacks.
    let private usableAddress (ip:IPAddress) =
        let address = if ip.IsIPv4MappedToIPv6 then ip.MapToIPv4() else ip
        not (IPAddress.IsLoopback address || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) &&
        not (address.AddressFamily=Sockets.AddressFamily.InterNetworkV6 &&
             address.GetAddressBytes().[0..11]=Array.zeroCreate<byte> 12)

    let private web (uri:Uri) =
        uri.IsAbsoluteUri && uri.Scheme=Uri.UriSchemeHttps && uri.UserInfo="" &&
        not uri.IsUnc && not uri.IsLoopback &&
        (let host = uri.IdnHost.TrimEnd('.')
         match IPAddress.TryParse host with
         | true,ip -> usableAddress ip
         | _ -> uri.HostNameType=UriHostNameType.Dns && host<>"" &&
                not (host.Equals("localhost",StringComparison.OrdinalIgnoreCase) ||
                     host.EndsWith(".localhost",StringComparison.OrdinalIgnoreCase)))

    /// Screen local DNS answers but keep the host for proxy routing and address fallback.
    /// The HTTP stack or proxy may resolve it again when connecting.
    let endpoint (uri:Uri) (addresses:IPAddress[]) =
        if not(web uri) || addresses.Length=0 || not(Array.forall usableAddress addresses) then None
        else Some uri

    let imageAddress (input:string) =
        let text = if isNull input then "" else input.Trim()
        let address =
            if text.StartsWith("//",StringComparison.Ordinal) then "https:"+text
            elif Regex.IsMatch(text,@"^[a-zA-Z][a-zA-Z0-9+.-]*:(?!\d+(?:[/?#]|$))") then text
            else "https://"+text
        match Uri.TryCreate(address,UriKind.Absolute) with
        | true,uri when web uri && not (text.Contains("\\")) && not (Seq.exists Char.IsControl text) ->
            Some(Uri(uri.GetLeftPart(UriPartial.Query)))
        | _ -> None

    type ImageError = Invalid | UnsupportedSvg | UnsupportedWebP
    exception ImageFailure of ImageError

    /// Keep redirects and page icons on the same HTTPS site and port.
    let allowed (source:Uri) (target:Uri) =
        web source && web target &&
        (target.IdnHost=source.IdnHost || target.IdnHost="www."+source.IdnHost || source.IdnHost="www."+target.IdnHost) &&
        target.Port=source.Port

    let private tag pattern =
        Regex(pattern,RegexOptions.IgnoreCase ||| RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds 200.)
    let private links = tag """(?s)<!--.*?-->|<script\b.*?</script\s*>|<link\s[^>]{1,4096}>"""
    let private attributes = tag """(?:^|\s)([\w:-]+)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))"""

    let private prefers = tag @"^(?:screen\s+and\s+)?\(\s*prefers-color-scheme\s*:\s*(light|dark)\s*\)$"
    let private candidates (page:Uri) (html:string) =
        links.Matches html |> Seq.cast<Match> |> Seq.choose(fun link ->
            if not (link.Value.StartsWith("<link",StringComparison.OrdinalIgnoreCase)) then None else
            let attrs =
                attributes.Matches link.Value |> Seq.cast<Match> |> Seq.map(fun attr ->
                    let value = attr.Groups.[2].Value+attr.Groups.[3].Value+attr.Groups.[4].Value
                    attr.Groups.[1].Value.ToLowerInvariant(),WebUtility.HtmlDecode(value).Trim())
                |> Map.ofSeq
            let get name = Map.tryFind name attrs |> Option.defaultValue ""
            let rel = (get "rel").ToLowerInvariant().Split([|' ';'\t';'\r';'\n'|],StringSplitOptions.RemoveEmptyEntries)
            let rank =
                if Array.contains "icon" rel then 0
                elif Array.exists (fun name -> name="apple-touch-icon" || name="apple-touch-icon-precomposed") rel then 1
                else 2
            let media = (get "media").ToLowerInvariant()
            let preference = prefers.Match media
            let scheme =
                if preference.Success then Some(if preference.Groups.[1].Value="dark" then Dark else Light)
                elif media="" || media="all" || media="screen" then Some Any
                else None
            match Uri.TryCreate(page,get "href") with
            | true,icon when rank<2 && get "href"<>"" && allowed page icon ->
                scheme |> Option.map(fun theme -> rank,(theme,icon))
            | _ -> None)
        |> Seq.sortBy fst |> Seq.map snd |> Seq.toList
        // Several sizes of the default icon may precede the theme-specific links.
        |> fun icons -> List.distinctBy fst icons @ icons |> List.distinct |> List.truncate 4

    let private bitmapPng limit maxSide (image:Image) =
        let side = max image.Width image.Height
        if side>maxSide then None else
        let scale n = max 1 (n * min limit side / side)
        use copy = new Bitmap(scale image.Width,scale image.Height)
        using (Graphics.FromImage copy) (fun g ->
            g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
            g.DrawImage(image,Rectangle(0,0,copy.Width,copy.Height)))
        use stream = new MemoryStream()
        copy.Save(stream,Imaging.ImageFormat.Png)
        Some(stream.ToArray())

    let private png maxSide (image:Image) = bitmapPng 256 maxSide image

    /// Re-encode only decoded pixels, without metadata or the downloaded container.
    let private decode maxSide (data:byte[]) =
        try
            use stream = new MemoryStream(data)
            if data.Length<8 then None
            elif data.[0..3]=[|0uy;0uy;1uy;0uy|] then
                use icon = new Icon(stream,64,64)
                use bitmap = icon.ToBitmap()
                png maxSide bitmap
            elif data.[0..3]=[|137uy;80uy;78uy;71uy|] || data.[0..1]=[|255uy;216uy|] ||
                 data.[0..2]=[|71uy;73uy;70uy|] || data.[0..1]=[|66uy;77uy|] then
                use image = Image.FromStream(stream,false,false)
                png maxSide image
            elif data.[0]=60uy || data.[0]=239uy || Char.IsWhiteSpace(char data.[0]) then
                use image = Win32.Forms.SvgBitmap.Render(data)
                if isNull image then None else
                use output = new MemoryStream()
                image.Save(output,Imaging.ImageFormat.Png)
                Some(output.ToArray())
            else None
        with _ -> None

    let normalize data = decode 1024 data

    let imageLimit = 4*1024*1024
    // Retain the source only while the inline crop editor is open.
    let private picture original bytes = {light=bytes;dark=None;direct=true;original=original}
    let fromBitmap (bitmap:Image) =
        png 4096 bitmap |> Option.map(fun bytes ->
            let original = if max bitmap.Width bitmap.Height>256 then bitmapPng 4096 4096 bitmap else None
            picture original bytes)
    let fromBytes (bytes:byte[]) =
        if bytes.Length>imageLimit then None else
        decode 4096 bytes |> Option.map(fun normalized ->
            let raster = [137uy;255uy;71uy;66uy] |> List.contains bytes.[0]
            picture (if raster then Some bytes else None) normalized)

    let crop (image:Bitmap) (box:Rectangle) =
        use region = image.Clone(box,Imaging.PixelFormat.Format32bppArgb)
        png 4096 region |> Option.map (picture None)

    /// Recognize image data before pasting into the shorter URL field.
    let isEncodedImage (text:string) =
        text.StartsWith("data:",StringComparison.OrdinalIgnoreCase) ||
        (text.Length>=12 && not(text.Contains(".")) && not(text.Contains(":")) &&
         (text.StartsWith("iVBOR",StringComparison.Ordinal) || text.StartsWith("/9j/",StringComparison.Ordinal) ||
          text.StartsWith("R0lG",StringComparison.Ordinal) || text.StartsWith("Qk",StringComparison.Ordinal) ||
          text.StartsWith("AAAB",StringComparison.Ordinal) || text.StartsWith("PHN2",StringComparison.Ordinal) || text.Length>=64))

    let internal imageBytes limit (text:string) =
        if text.Length>limit*3/2 then None else
        let payload =
            if text.StartsWith("data:",StringComparison.OrdinalIgnoreCase) then
                let comma = text.IndexOf(',')
                if comma>0 && comma<256 && text.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase) &&
                   text.Substring(0,comma).EndsWith(";base64",StringComparison.OrdinalIgnoreCase) then
                    text.Substring(comma+1)
                else ""
            else text
        try
            let data = Convert.FromBase64String payload
            if data.Length>0 && data.Length<=limit then Some data else None
        with :? FormatException -> None

    let fromBase64 text = imageBytes imageLimit text |> Option.bind fromBytes

    let private request (client:HttpClient) (token:CancellationToken) (uri:Uri) limit =
        let rec read (url:Uri) redirects = async {
            token.ThrowIfCancellationRequested()
            if not(web url) then raise BlockedAddress
            let! addresses = Dns.GetHostAddressesAsync(url.IdnHost) |> Async.AwaitTask
            token.ThrowIfCancellationRequested()
            let remote = endpoint url addresses |> Option.defaultWith(fun () -> raise BlockedAddress)
            use message = new HttpRequestMessage(HttpMethod.Get,remote)
            message.Headers.ConnectionClose <- Nullable true
            use! response = client.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,token) |> Async.AwaitTask
            let code = int response.StatusCode
            let location = response.Headers.Location
            if code>=300 && code<400 && redirects>0 && not (isNull location) then
                let next = Uri(url,location)
                // Release this connection before following another redirect to the same host.
                response.Dispose()
                if allowed url next then return! read next (redirects-1) else return None
            elif not response.IsSuccessStatusCode then return None
            else
                let media = response.Content.Headers.ContentType
                let mime = if isNull media then "" else media.MediaType.ToLowerInvariant()
                let limit = if mime="text/html" || mime="application/xhtml+xml" then min limit (256*1024) else limit
                use! source = response.Content.ReadAsStreamAsync() |> Async.AwaitTask
                use abort = token.Register(fun () -> source.Dispose())
                use output = new MemoryStream()
                let buffer = Array.zeroCreate<byte> 8192
                let mutable more = true
                while more && output.Length<int64 limit do
                    let! count = source.ReadAsync(buffer,0,min buffer.Length (limit-int output.Length),token) |> Async.AwaitTask
                    if count=0 then more <- false else output.Write(buffer,0,count)
                return Some(url,mime,output.ToArray()) }
        async {
            try return! read uri 3
            with
            | :? HttpRequestException | :? IOException | :? UriFormatException | :? Sockets.SocketException -> return None }

    let private pageIcon (get:Uri -> int -> Async<(Uri*string*byte[]) option>) (site:Uri) (home:Uri) html =
        let decoded = Collections.Generic.Dictionary<Uri,byte[] option>()
        let image url = async {
            match decoded.TryGetValue url with
            | true,data -> return data
            | _ ->
                let! result = get url (1024*1024+1)
                let data = result |> Option.bind(fun (_,_,bytes) -> if bytes.Length>1024*1024 then None else normalize bytes)
                decoded.[url] <- data
                return data }
        let rec first urls = async {
            match urls with
            | [] -> return None
            | head::rest ->
                let! data = image head
                if data.IsSome then return data else return! first rest }
        async {
            let links =
                // GitHub switches its icon with script. Only use these fixed first-party assets.
                if home.IsDefaultPort && (home.IdnHost="github.com" || home.IdnHost="www.github.com") then
                    [Light,Uri("https://github.githubassets.com/favicons/favicon.png")
                     Dark,Uri("https://github.githubassets.com/favicons/favicon-dark.png")]
                else candidates home html
            let urls scheme = links |> List.choose(fun (theme,url) -> if theme=scheme then Some url else None)
            let defaults = [Uri(home,"/favicon.ico");Uri(site,"/favicon.ico")]
            let! light = first (urls Light @ urls Any @ defaults |> List.distinct)
            let! dark = first (urls Dark)
            match light,dark with
            | Some normal, Some other when normal<>other -> return Some {light=normal;dark=Some other;direct=false;original=None}
            | Some normal,_ | None,Some normal -> return Some {light=normal;dark=None;direct=false;original=None}
            | _ -> return None }

    /// Reuse the first GET for both cases. Signed image URLs often have no extension.
    let find (get:Uri -> int -> Async<(Uri*string*byte[]) option>) (site:Uri) = async {
        let! response = get site (imageLimit+1)
        match response with
        | None when site.AbsolutePath="/" && site.Query="" -> return! pageIcon get site site ""
        | None -> return None
        | Some(url,mime,bytes) ->
            let prefix = Encoding.UTF8.GetString(bytes,0,min bytes.Length 1024).TrimStart(char 0xfeff).TrimStart()
            let starts value = prefix.StartsWith(value,StringComparison.OrdinalIgnoreCase)
            let svg = starts "<svg" || (starts "<?xml" && prefix.Contains("<svg"))
            let html = not svg && (starts "<!doctype html" || starts "<html" || starts "<head" ||
                                   starts "<link" || starts "<!--" || mime="text/html" || mime="application/xhtml+xml")
            match (if html && starts "<" then None else fromBytes bytes) with
            | Some art -> return Some art
            | None when html ->
                let markup = Encoding.UTF8.GetString(bytes,0,min bytes.Length (256*1024))
                return! pageIcon get site url markup
            | None when svg || mime="image/svg+xml" || url.AbsolutePath.EndsWith(".svgz",StringComparison.OrdinalIgnoreCase) ->
                return raise (ImageFailure UnsupportedSvg)
            | None when mime="image/webp" || (starts "RIFF" && bytes.Length>=12 && Encoding.ASCII.GetString(bytes,8,4)="WEBP") ->
                return raise (ImageFailure UnsupportedWebP)
            | None -> return raise (ImageFailure Invalid) }

    let private download (site:Uri) (token:CancellationToken) run = async {
        if not(web site) then raise BlockedAddress
        use handler = new HttpClientHandler(AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,
                                            AutomaticDecompression=(DecompressionMethods.GZip ||| DecompressionMethods.Deflate))
        use client = new HttpClient(handler)
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WindowTabs")
        return! run (request client token) site }

    let fetch site token = download site token find

    /// Keep the original raster for the background cropper. A web page's
    /// favicon is never a substitute for a missing background image.
    let internal fetchImage limit site token =
        download site token (fun get url -> async {
            let! response = get url (limit+1)
            return
                match response with
                | Some(_,mime,data) when mime<>"text/html" && mime<>"application/xhtml+xml" &&
                                         data.Length>0 && data.Length<=limit -> Some data
                | _ -> None })

    let save (folder:string) choice (data:Artwork) =
        try
            let primary,alternate,suffix =
                match choice,data.dark with
                | DirectImage,_ -> data.light,None,".fixed.png"
                | LightBackground,Some _ -> data.light,None,".fixed.png"
                | DarkBackground,Some dark -> dark,None,".fixed.png"
                | _ -> data.light,data.dark,".png"
            use hash = Security.Cryptography.SHA256.Create()
            let content = match alternate with None -> primary | Some dark -> Array.append primary dark
            let file = Path.Combine(folder,BitConverter.ToString(hash.ComputeHash content).Replace("-","")+suffix)
            Directory.CreateDirectory folder |> ignore
            let write name bytes = if not(File.Exists name) then File.WriteAllBytes(name,bytes)
            alternate |> Option.iter(write (GroupIconFile.darkPath file))
            write file primary
            Some file
        with _ -> None
