internal enum LoopbackCommand
{
    Start,
    StartWildcard,
    Collision,
    ConstructSocketError,
    Exchange,
    CancelAccept,
    CancelRead,
    StopAccept,
    Cancel,
    Stop,
    Observe
}

internal enum LoopbackStage
{
    Idle,
    Accepting,
    Accepted,
    FirstByte,
    Exchanged,
    AcceptCanceled,
    ReadCanceled,
    Stopped,
    Denied,
    AddressOccupied
}
