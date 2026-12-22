namespace Bemo

open System
open System.Runtime.InteropServices
open System.Windows.Forms

type KeyboardHookCallback = IntPtr * KBDLLHOOKSTRUCT -> int option

module KeyboardTiming =
    // SendInput callers can supply their own timestamps.
    let delayed time (data:KBDLLHOOKSTRUCT) =
        data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED=0 && data.time<>0 && time-data.time>=1000

[<ReferenceEquality>]
type private KeyboardRegistration = {
    callback: KeyboardHookCallback
    reset: unit -> unit
    mutable active: bool
    mutable handle: IDisposable option
    mutable seen: int
    mutable missing: bool }

/// Windows can silently remove just one hook from the chain. Preserve the order of
/// the surviving hooks, including any shortcut recorder ahead of the switcher.
type KeyboardHookChain(install:KeyboardHookCallback -> IDisposable option, schedule:int -> unit, now:unit -> int) =
    let slots = Collections.Generic.List<KeyboardRegistration>()
    let mutable generation = obj()
    let mutable inside = 0
    let mutable deferred = false
    let mutable retries = 0
    let mutable lastAttempt = now()-2000
    let mutable disposed = false
    let seen slot time =
        slot.seen <- time
        slot.missing <- false
    let attach slot version =
        install (fun input ->
            if disposed || not slot.active || not (obj.ReferenceEquals(generation,version)) then None
            else
                let message,data = input
                let started = now()
                seen slot started
                inside <- inside+1
                try
                    // A timed-out press may already have reached Windows. Do not
                    // enqueue an action that would run before the recovery timer.
                    // Releases still have to clear any outstanding captures.
                    let down = int message=WindowMessages.WM_KEYDOWN || int message=WindowMessages.WM_SYSKEYDOWN
                    let result =
                        if down && KeyboardTiming.delayed started data then None
                        else slot.callback input
                    // Older hooks cannot see this event. Account for it without
                    // cancelling a check for an earlier event they actually missed.
                    if result.IsSome then
                        let older = if slot.active then slots.IndexOf(slot) else slots.Count
                        for i in 0..older-1 do slots.[i].seen <- started
                    result
                finally
                    inside <- inside-1
                    let finished = now()
                    if slot.active && (KeyboardTiming.delayed finished data || finished-started>=1000) then
                        slot.missing <- true
                        deferred <- true
                    if inside=0 && deferred && not disposed then
                        deferred <- false
                        schedule 50)
    let release (handle:IDisposable option) = handle |> Option.iter(fun item -> item.Dispose())
    member _.Count = slots.Count
    member _.Register(callback,reset) =
        if disposed then raise (ObjectDisposedException("KeyboardHookChain"))
        let slot = { callback=callback; reset=reset; active=true; handle=None; seen=now(); missing=false }
        slots.Add slot
        slot.handle <- attach slot generation
        if slot.handle.IsNone then schedule 50
        { new IDisposable with
            member _.Dispose() =
                if slot.active then
                    slot.active <- false
                    slots.Remove slot |> ignore
                    release slot.handle
                    slot.handle <- None }

    /// Allow for event coalescing and message ordering. A callback during the grace
    /// period clears suspicion without changing any registrations.
    member _.Activity(posted:int) =
        let time = now()
        if not disposed then
            // Backlogged notifications can predate a healthy callback or a new hook.
            let age = uint32 (time-posted)
            let mutable check = false
            for slot in slots do
                let elapsed = uint32 (time-slot.seen)
                if elapsed>age && elapsed-age>=50u then
                    slot.missing <- true
                    check <- true
            if check then
                // A second stall can happen before the cooldown expires. Do not
                // make recovery depend on yet another press after that point.
                let since = uint32 (time-lastAttempt)
                schedule (if since>=2000u then 50 else max 50 (2000-int since))

    member _.Check() =
        if disposed || slots.Count=0 then None
        elif inside>0 then deferred <- true; None
        elif not (slots.Exists(fun slot -> slot.missing || slot.handle.IsNone)) then
            retries <- 0
            None
        else
            lastAttempt <- now()
            let current = slots.ToArray()
            let next = obj()
            let replacements = current |> Array.map(fun slot -> attach slot next)
            if Array.exists Option.isNone replacements then
                // Keep any live hooks if even one replacement could not be installed.
                replacements |> Array.iter release
                if retries<2 then
                    retries <- retries+1
                    schedule (500*retries)
                else retries <- 0
                Some false
            else
                retries <- 0
                generation <- next
                for i in 0..current.Length-1 do
                    let slot = current.[i]
                    let previous = slot.handle
                    slot.handle <- replacements.[i]
                    seen slot lastAttempt
                    release previous
                // A reset can close the switcher and dispose its temporary hook.
                for slot in current do
                    if slot.active then slot.reset()
                Some true

    interface IDisposable with
        member _.Dispose() =
            disposed <- true
            for slot in slots do
                slot.active <- false
                release slot.handle
                slot.handle <- None
            slots.Clear()

module KeyboardHooks =
    let mutable private recovered = 0L
    let mutable private failures = 0L
    let counts() = recovered,failures

    let private install (callback:KeyboardHookCallback) =
        let proc nCode wParam lParam =
            let result =
                if nCode<0 then None
                else callback(wParam,Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam))
            match result with
            | Some rv -> rv
            | None -> WinUserApi.CallNextHookEx(IntPtr.Zero,nCode,wParam,lParam)
        let del = HOOKPROC(proc)
        let id = WinUserApi.SetWindowsHookEx(WindowHookTypes.WH_KEYBOARD_LL,del,WinBaseApi.GetModuleHandle(IntPtr.Zero),0)
        if id=IntPtr.Zero then None
        else
            Some { new IDisposable with
                    member _.Dispose() =
                        WinUserApi.UnhookWindowsHookEx(id) |> ignore
                        GC.KeepAlive(del) }

    type private Owner() =
        let timer = new Timer()
        let schedule delay =
            if not timer.Enabled then
                timer.Interval <- delay
                timer.Start()
        let now() = Environment.TickCount
        let chain = new KeyboardHookChain(install,schedule,now)
        let activity = new KeyboardActivityWindow(Action<int> chain.Activity)
        let fallback = new Timer(Interval=500)
        do
            timer.Tick.Add(fun _ ->
                timer.Stop()
                match chain.Check() with
                | Some true -> recovered <- recovered+1L
                | Some false -> failures <- failures+1L
                | None -> ())
            // Another raw keyboard consumer in this process must keep its registration.
            if not activity.Registered then
                let mutable previous = now()
                fallback.Tick.Add(fun _ ->
                    let time = now()
                    if time-previous>=1000 then chain.Activity(time)
                    previous <- time)
                fallback.Start()
        member _.Chain = chain
        interface IDisposable with
            member _.Dispose() =
                timer.Dispose()
                fallback.Dispose()
                activity.Dispose()
                (chain :> IDisposable).Dispose()

    let private owner = new Threading.ThreadLocal<Owner option>(fun () -> None)
    let register callback reset =
        let current =
            match owner.Value with
            | Some value -> value
            | None ->
                let value = new Owner()
                owner.Value <- Some value
                value
        let subscription = current.Chain.Register(callback,reset)
        let mutable active = true
        { new IDisposable with
            member _.Dispose() =
                if active then
                    active <- false
                    subscription.Dispose()
                    if current.Chain.Count=0 then
                        owner.Value <- None
                        (current :> IDisposable).Dispose() }
