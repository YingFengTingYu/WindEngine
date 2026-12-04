Imports System
Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic
Imports Microsoft.VisualBasic.CompilerServices

Public Module VisualBasicRules
    Public Sub Main(args As String())
        GetType(VisualBasicRules).GetMethod(args(0)).Invoke(Nothing, Nothing)
    End Sub

    Public Sub AwardCoins()
        Dim points As Object = 7
        Dim score As Integer = 30
        Try
            RawSignals.Raise(points)
        Catch signal As RuntimeWrappedException When ReferenceEquals(points, signal.WrappedException)
            Console.WriteLine(ReferenceEquals(Err.GetException(), signal))
            score += DirectCast(signal.WrappedException, Integer)
        End Try
        Console.WriteLine(score)
        Console.WriteLine(Err.GetException() Is Nothing)
    End Sub

    Private Class RuleException
        Inherits Exception
    End Class

    Public Sub ErrorLines()
        Dim slot As ErrObject = Err()
        Dim first As New RuleException()
        Dim second As New InvalidOperationException()
        ProjectData.SetProjectError(first, 37)
        Console.WriteLine(ReferenceEquals(slot.GetException(), first))
        ProjectData.SetProjectError(first)
        Console.WriteLine(slot.Erl)
        ProjectData.SetProjectError(second)
        Console.WriteLine(slot.Erl)
        Console.WriteLine(ReferenceEquals(slot.GetException(), second))
        ProjectData.SetProjectError(second, 53)
        Console.WriteLine(Err.Erl)
        slot.Clear()
        Console.WriteLine(ReferenceEquals(slot, Err()))
        Console.WriteLine(Err.Erl)
        Console.WriteLine(slot.GetException() Is Nothing)
    End Sub

    Public Sub ResumeScoring()
        Dim score As Integer = 30
        On Error Resume Next
10:     score += 2
20:     RawSignals.Raise("bonus unavailable")
30:     Console.WriteLine(TypeOf Err.GetException() Is RuntimeWrappedException)
40:     Console.WriteLine(Err.Erl)
50:     score += 7
60:     On Error GoTo 0
70:     Console.WriteLine(score)
    End Sub

    Public Sub NumberAndRecovery()
        Dim coins As Integer = 1
        Dim score As Integer = 30
        On Error Resume Next
10:     coins -= 1
20:     score += 12 \ coins
30:     If Err.Number = 11 Then score += 7
40:     Console.WriteLine(Err.Number)
50:     Console.WriteLine(Err.Erl)
60:     Console.WriteLine(score)
70:     Err.Clear()
80:     Console.WriteLine(Err.Number)
    End Sub

    Public Sub CapturedNumbers()
        Dim slot = Err()
        For Each problem As Exception In New Exception() {New FormatException("coin"), New OverflowException(),
                New IndexOutOfRangeException(), New NullReferenceException(), New MissingMethodException(), New RuleException()}
            ProjectData.SetProjectError(problem, 17)
            Console.WriteLine(slot.Number)
            Console.WriteLine(ReferenceEquals(slot.GetException(), problem))
        Next
        slot.Number = &H800A0035
        slot.Description = "custom"
        Dim same = slot.GetException()
        ProjectData.SetProjectError(same)
        Console.WriteLine(slot.Number)
        Console.WriteLine(slot.Description)
        Console.WriteLine(slot.Erl)
        ProjectData.SetProjectError(New FormatException("again"))
        Console.WriteLine(slot.Number)
        Console.WriteLine(slot.Description)
        Console.WriteLine(slot.Erl)
        slot.Clear()
        Console.WriteLine(slot.Description = "")
    End Sub

    Public Sub AssignedNumbers()
        For Each code As Integer In New Integer() {0, 5, 65535, &H800A000B, &H80070005, 65536}
            Try
                Err.Number = code
                Console.WriteLine(Err.Number)
            Catch problem As Exception
                Console.WriteLine(problem.GetType().Name)
            End Try
        Next
    End Sub

    Public Sub RaisedAward()
        Dim score = 30
        Try
            Err.Raise(53, "AwardPack", "missing bonus table", "game-help", 12)
        Catch problem As Exception
            Console.WriteLine(problem.GetType().FullName)
            Console.WriteLine(ReferenceEquals(problem, Err.GetException()))
            Console.WriteLine(Err.Source)
            Console.WriteLine(Err.Description)
            Console.WriteLine(Err.HelpFile)
            Console.WriteLine(Err.HelpContext)
            If Err.Number = 53 Then score += 7
        End Try
        Console.WriteLine(score)
        Console.WriteLine(Err.Number)
        Try
            Err.Raise(6)
        Catch problem As OverflowException
            Console.WriteLine(Err.Source)
            Console.WriteLine(Err.Description = ErrorToString(6))
        End Try
    End Sub

    Public Sub ErrorStatement()
        Dim code As Integer = 11
        Try
            Error code
        Catch problem As DivideByZeroException
            Console.WriteLine(Err.Number)
            Console.WriteLine(Err.Description = ErrorToString(code))
            Console.WriteLine(ReferenceEquals(Err.GetException(), problem))
        End Try
        For Each value As Integer In New Integer() {5, 53, &H800A0035, 65535, &H80070005, 0, 65536}
            Try
                Dim problem = ProjectData.CreateProjectError(value)
                Console.WriteLine(problem.GetType().Name)
                Console.WriteLine(problem.Message)
                Console.WriteLine(Err.Number)
                Console.WriteLine(Err.GetException() Is Nothing)
                ProjectData.SetProjectError(problem)
                Console.WriteLine(Err.Description = problem.Message)
            Catch problem As Exception
                Console.WriteLine(problem.GetType().Name)
            End Try
        Next
    End Sub

    Private Class NamedRuleError
        Inherits Exception
        Public Reads As Integer
        Public Overrides ReadOnly Property Message As String
            Get
                Reads += 1
                Return "rule " & Reads.ToString()
            End Get
        End Property
        Public Overrides Property Source As String = "bonus-rules"
        Public Overrides Property HelpLink As String = "handbook#31"
    End Class

    Public Sub GuestMetadata()
        Dim problem As New NamedRuleError()
        ProjectData.SetProjectError(problem, 70)
        Console.WriteLine(problem.Reads)
        Console.WriteLine(Err.Number)
        Console.WriteLine(Err.Description)
        Console.WriteLine(ErrorToString())
        Console.WriteLine(problem.Reads)
        Console.WriteLine(Err.Source)
        Console.WriteLine(Err.HelpFile)
        Console.WriteLine(Err.HelpContext)
        Console.WriteLine(ReferenceEquals(problem, Err.GetException()))
        Dim plain As New RuleException()
        plain.HelpLink = "guide#13"
        ProjectData.SetProjectError(plain)
        Console.WriteLine(Err.Source Is Nothing)
        Console.WriteLine(Err.HelpFile)
        Console.WriteLine(Err.HelpContext)
        Try
            Throw plain
        Catch
            Err.Clear()
            ProjectData.SetProjectError(plain)
            Console.WriteLine(Err.Source)
        End Try
    End Sub

    Public Sub PropertyOverrides()
        Dim slot = Err()
        slot.Source = "map"
        slot.HelpContext = 18
        slot.HelpFile = "quest"
        slot.Description = Nothing
        Console.WriteLine(ErrorToString() Is Nothing)
        Console.WriteLine(slot.Source)
        Console.WriteLine(slot.HelpContext)
        Console.WriteLine(slot.HelpFile)
        slot.Number = 7
        Try
            slot.Raise(5, Nothing, 41)
        Catch problem As ArgumentException
            Console.WriteLine(slot.Description)
            Console.WriteLine(slot.Source)
            Console.WriteLine(slot.HelpContext)
            Console.WriteLine(slot.HelpFile)
            Console.WriteLine(slot.Number)
        End Try
        Console.WriteLine(slot.Source = "" AndAlso slot.HelpFile = "" AndAlso slot.HelpContext = 0)
    End Sub

    Private Class MissingRule
        Inherits MissingMemberException
    End Class
    Private Class InvalidVariant
        Inherits System.Runtime.InteropServices.InvalidOleVariantTypeException
    End Class
    Private Class DeniedAccess
        Inherits AccessViolationException
    End Class
    Public Sub InheritedNumbers()
        For Each problem As Exception In New Exception() {New MissingRule(), New InvalidVariant(), New DeniedAccess()}
            ProjectData.SetProjectError(problem)
            Console.WriteLine(Err.Number)
            Console.WriteLine(ReferenceEquals(Err.GetException(), problem))
        Next
        For Each problem As Exception In New Exception() {New MissingMemberException("member"), New System.Runtime.InteropServices.InvalidOleVariantTypeException("variant"), New AccessViolationException("explicit")}
            Try
                Throw problem
            Catch caught As Exception
                Console.WriteLine(Err.Number)
                Console.WriteLine(Err.Description)
                Console.WriteLine(ReferenceEquals(caught, problem))
            End Try
        Next
    End Sub

    Public Sub SessionState()
        Console.WriteLine(Err.Number)
        Console.WriteLine(Err.Erl)
        Console.WriteLine(Err.GetException() Is Nothing)
        ProjectData.SetProjectError(New FormatException("map"), 94)
        Console.WriteLine(Err.Number)
        Console.WriteLine(Err.Erl)
    End Sub

    Public Sub BuiltInMetadata()
        Dim problem As New InvalidOperationException("award")
        ProjectData.SetProjectError(problem)
        Console.WriteLine(Err.Source Is Nothing)
        Err.Clear()
        Try
            Throw problem
        Catch caught As InvalidOperationException
            Console.WriteLine(Err.Source)
            Console.WriteLine(caught.Source)
            caught.Source = "score-table"
            caught.HelpLink = "rules#9"
            Err.Clear()
            ProjectData.SetProjectError(caught)
            Console.WriteLine(Err.Source)
            Console.WriteLine(Err.HelpFile)
            Console.WriteLine(Err.HelpContext)
        End Try
    End Sub
End Module
