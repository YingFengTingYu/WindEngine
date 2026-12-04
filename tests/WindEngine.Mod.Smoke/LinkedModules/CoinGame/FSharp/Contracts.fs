module CoinContracts

open System

type private Counter(value: int) =
    member val Value = value with get, set

[<Struct>]
type private Quantity = { mutable Value: int }

let ListIdentity () =
    let empty : int list = []
    let repeated = List.replicate 1 42
    Console.WriteLine(Object.ReferenceEquals(List.replicate 0 42, empty))
    Console.WriteLine(Object.ReferenceEquals(repeated.Tail, empty))
    Console.WriteLine(Object.ReferenceEquals(List.map (fun x -> x + 1) empty, empty))
    Console.WriteLine(Object.ReferenceEquals(empty, ([] : string list)))
    Console.WriteLine(repeated.Head)
    try
        List.replicate -1 10 |> ignore
        Console.WriteLine("accepted negative length")
    with :? ArgumentException as error ->
        Console.WriteLine(error.GetType().Name)
        Console.WriteLine(error.ParamName)

let RepeatedValues () =
    let counter = Counter(6)
    let references = List.replicate 2 counter
    references.Head.Value <- 9
    Console.WriteLine(Object.ReferenceEquals(counter, references.Tail.Head))
    Console.WriteLine(references.Tail.Head.Value)
    let mutable input = { Value = 6 }
    let values = List.replicate 2 input
    input.Value <- 9
    let mutable copy = values.Head
    copy.Value <- 12
    Console.WriteLine(values.Head.Value)
    Console.WriteLine(values.Tail.Head.Value)
    Console.WriteLine(copy.Value)

let DecodeCheckpoint () =
    Console.WriteLine(Convert.ToHexString(Convert.FromHexString("00a3FF")))
    let slice = "x0e1Fy".AsSpan(1, 4)
    Console.WriteLine(Convert.ToHexString(Convert.FromHexString(slice)))
    Console.WriteLine(Object.ReferenceEquals(Convert.FromHexString(""), Array.Empty<byte>()))
    Console.WriteLine(Object.ReferenceEquals(Convert.FromHexString(ReadOnlySpan<char>.Empty), Array.Empty<byte>()))
    try Convert.FromHexString(null: string) |> ignore
    with :? ArgumentNullException as error -> Console.WriteLine(error.ParamName)
    try Convert.FromHexString("0") |> ignore
    with :? FormatException -> Console.WriteLine("odd length")
    try Convert.FromHexString("0Z".AsSpan()) |> ignore
    with :? FormatException -> Console.WriteLine("invalid digit")

[<EntryPoint>]
let main args =
    match args[0] with
    | "ListIdentity" -> ListIdentity()
    | "RepeatedValues" -> RepeatedValues()
    | "DecodeCheckpoint" -> DecodeCheckpoint()
    | name -> invalidArg "args" name
    0
