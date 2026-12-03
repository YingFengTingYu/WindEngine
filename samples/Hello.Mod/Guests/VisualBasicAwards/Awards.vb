Imports WindEngine.[Mod]

Public Module Awards
    Private Sub AddBonus(ByRef score As Integer, bonus As Integer)
        score += bonus
    End Sub

    <ModCallback("score.award.v1")>
    Public Function Award(points As Integer) As Integer
        Dim score = Convert.ToInt32(ModApi.Proceed())
        Dim round = DirectCast(ModApi.Call("round"), String)
        If round <> "final" Then Return score
        Select Case points
            Case 0 To 9
                AddBonus(score, 1)
            Case Else
                AddBonus(score, 4)
        End Select
        Return score
    End Function
End Module
