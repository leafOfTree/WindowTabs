namespace Bemo
open System.Windows.Forms

[<AllowNullLiteral>]
type INode =
    abstract member showSettings : bool

type TextEditor() =
    let control = new TextBox()
    interface IPropEditor with
        member x.value 
            with get() = box(control.Text)
            and set(newValue) = control.Text <- unbox<string>(newValue)
        member x.control = control :> Control
        member x.changed = control.TextChanged |> Event.map ignore
