Option Strict On
Option Infer On

Imports System
Imports WindEngine.Mod

Public NotInheritable Class CoinAwards
    <ModEntry>
    Public Shared Sub Initialize()
        Dim assembly = GetType(CoinAwards).Assembly
        Dim rules = assembly.GetModule("CoinAwardRules.netmodule")
        If rules Is Nothing OrElse rules IsNot GetType(CoinAwardRules).Module Then
            Throw New InvalidOperationException("Could not load the linked award module.")
        End If
#If CHECK_MODULE_NAMES Then
        Dim manifest = assembly.ManifestModule
        If manifest.Name <> "CoinAwards.dll" OrElse manifest.ScopeName <> "CoinAwards.VB.dll" OrElse
            manifest.ToString() <> manifest.ScopeName OrElse assembly.GetModule(manifest.ScopeName) IsNot manifest OrElse
            assembly.GetModule(manifest.Name) IsNot Nothing Then
            Throw New InvalidOperationException("The loaded VB manifest has inconsistent module names.")
        End If
#End If
        Dim visits As Integer = 0
        Dim matches = rules.FindTypes(Function(candidate, criteria)
                                          visits += 1
                                          Return String.Equals(candidate.Name, DirectCast(criteria, String), StringComparison.OrdinalIgnoreCase)
                                      End Function, "coinawardrules")
        If visits = 0 OrElse matches.Length <> 1 OrElse matches(0).Module IsNot rules Then
            Throw New InvalidOperationException("Could not discover the linked award rules.")
        End If
        matches(0).GetMethod(NameOf(CoinAwardRules.Initialize)).Invoke(Nothing, Nothing)
    End Sub
End Class
