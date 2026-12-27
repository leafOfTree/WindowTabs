namespace Bemo

open System
open System.Drawing
open System.Windows.Forms

/// Show the resolved shade beside its source, including automatic colours.
type private ThemeColorSource(label:string) =
    inherit SettingsRadio(Text=label,UseMnemonic=false,AutoSize=false,Cursor=Cursors.Hand)
    let mutable sample = Color.Empty
    member this.MeasureWidth() =
        this.Font <- SettingsUi.bodyFont()
        this.TrailingSpace <- Dpi.scale 90
        this.PreferredSize.Width
    member this.ShowColor color =
        this.AccessibleName <- this.Text+" · "+SettingsHex.format color
        if sample<>color then
            sample <- color
            this.Invalidate()
    override this.OnPaint(e) =
        base.OnPaint(e)
        let p = SettingsColors.current()
        let x = this.Width-this.TrailingSpace
        let size = Dpi.scale 13
        let dot = Rectangle(x,(this.Height-size)/2,size,size)
        let g = e.Graphics
        use fill = new SolidBrush(sample)
        use rim = new Pen(Color.FromArgb(80,p.text))
        g.FillEllipse(fill,dot)
        g.DrawEllipse(rim,dot)
        let code = Rectangle(dot.Right,0,this.Width-dot.Right-Dpi.scale 3,this.Height)
        let ink = if this.Highlighted then SystemColors.HighlightText else p.description
        let flags = TextFormatFlags.NoPrefix ||| TextFormatFlags.SingleLine ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.Right
        let font = SettingsUi.font (SettingsUi.smallFamily()) 9.5f FontStyle.Regular
        TextRenderer.DrawText(g,SettingsHex.format sample,font,code,ink,flags)


/// Every picker keeps its source separate from the resolved shade. Only the theme
/// editor has fields that can also inherit another colour from the draft.
type internal ColorSourcePanel(name:string,inheritable:bool,change:ThemeColorToken option -> unit) as this =
    inherit Panel(Name=name+"-sources")
    let mutable binding = false
    let mutable shade = Color.Empty
    let choices =
        [| yield "fixed",Strings.Themes.fixedColor,(fun () -> Some(FixedColor shade))
           yield "windows",Strings.Themes.systemAccent,(fun () -> Some(AccentToken WindowsAccent))
           yield "adaptive",Strings.Themes.adaptiveAccent,(fun () -> Some(AccentToken AdaptiveAccent))
           if inheritable then yield "auto",Strings.Themes.autoColor,(fun () -> None) |]
    let buttons =
        choices |> Array.mapi(fun index (key,label,token) ->
            let button = new ThemeColorSource(tr label,Name=name+"-"+key,TabIndex=index)
            button.CheckedChanged.Add(fun _ ->
                if button.Checked && not binding then change (token()))
            this.Controls.Add(button)
            button)
    do
        this.SizeChanged.Add(fun _ ->
            let height = Dpi.scale 28
            buttons |> Array.iteri(fun index button ->
                button.SetBounds(0,Dpi.scale 6+index*height,this.Width,height)))
        this.Paint.Add(fun e ->
            use pen = new Pen((SettingsColors.current()).border)
            e.Graphics.DrawLine(pen,0,0,this.Width,0))
    member _.Measure() =
        let width = buttons |> Array.map(fun button -> button.MeasureWidth()) |> Array.max
        Size(width+Dpi.scale 8,Dpi.scale 28*buttons.Length+Dpi.scale 6)
    member _.ShowSource(dark,current,inherited:(LocalizedText*Color) option) =
        let resolve = function
            | Some token -> SystemAccent.color dark token
            | None -> snd (Option.get inherited)
        binding <- true
        try
            shade <- resolve current
            let mutable label = ""
            choices |> Array.iteri(fun i (_,_,token) ->
                let item = token()
                let button = buttons.[i]
                if item.IsNone then button.Text <- tr (fst (Option.get inherited))
                button.ShowColor(resolve item)
                if item=current then
                    button.Checked <- true
                    if i<>0 then label <- button.Text)
            label,shade
        finally binding <- false

type internal LinkedColorInput(name:string, ?inheritColor:bool) as this =
    inherit SettingsColorInput()
    let editor = this :> IPropEditor
    let changed = Event<ThemeColorToken option>()
    let mutable binding = false
    let mutable state = None
    let mutable dark = false
    let mutable inherited = None
    let select token =
        if not binding then
            this.Bind(dark,token,inherited,false)
            changed.Trigger token
    let sources = new ColorSourcePanel(name,defaultArg inheritColor false,select)
    do
        this.Name <- name
        this.AddPickerOptions(sources,sources.Measure)
        editor.changed.Add(fun () -> select (Some(FixedColor(unbox editor.value))))
    member _.TokenChanged = changed.Publish
    member _.Token = state
    member _.Binding = binding
    member _.Bind(isDark,value,fallback,keepText) =
        binding <- true
        try
            dark <- isDark
            state <- value
            inherited <- fallback
            let label,shade = sources.ShowSource(dark,value,fallback)
            this.SourceLabel <- label
            if not keepText then editor.value <- box shade
        finally binding <- false
    member this.ShowToken(isDark,value) =
        this.Bind(isDark,Some value,None,false)
    member this.FitSource() =
        let width = TextRenderer.MeasureText(this.SourceLabel,this.Font).Width+Dpi.scale 50
        this.Width <- max (Dpi.scale 120) (min (Dpi.scale 210) width)
    member this.Code =
        match state with
        | Some(AccentToken source) -> SystemAccent.format source
        | _ -> this.TextBox.Text.Trim()
