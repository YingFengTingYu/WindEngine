Imports System.Globalization
Imports System.Resources
Imports WindEngine.Mod
Imports Labels = ResourceGuest.My.Resources.Strings

Public Class Probe
    Public Shared Sub Main(args As String())
        If args.Length = 1 AndAlso args(0) = "invariant" Then
            ObserveInvariant()
            Return
        End If
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-CA")
        Observe()
    End Sub

    <ModCallback("resource.verify")>
    Public Shared Sub Observe()
        Dim manager = Labels.ResourceManager
        Console.WriteLine(manager.BaseName)
        Console.WriteLine(Labels.Greeting)
        Labels.Culture = CultureInfo.InvariantCulture
        Console.WriteLine(Labels.Greeting)
        Labels.Culture = CultureInfo.GetCultureInfo("fr")
        Console.WriteLine(Labels.Greeting)
        Dim canada = CultureInfo.GetCultureInfo("fr-CA")
        Console.WriteLine(manager.GetString("ParentOnly", canada))
        Console.WriteLine(manager.GetString("Fallback", canada))
        Console.WriteLine(manager.GetString("Empty", canada).Length)
        Console.WriteLine(If(manager.GetString("greeting", canada), "<missing>"))
        manager.IgnoreCase = True
        Console.WriteLine(manager.GetString("greeting", canada))
        manager.ReleaseAllResources()
        Console.WriteLine(manager.GetString("Greeting", CultureInfo.GetCultureInfo("fr-FR")))
    End Sub

    Public Shared Sub ObserveLocalized()
        Labels.Culture = CultureInfo.GetCultureInfo("fr-CA")
        Observe()
    End Sub

    Public Shared Sub ObserveInvariant()
        Labels.Culture = CultureInfo.InvariantCulture
        Dim manager = Labels.ResourceManager
        Console.WriteLine(manager.BaseName)
        Console.WriteLine(Labels.Greeting)
        Console.WriteLine(manager.GetString("Fallback", CultureInfo.InvariantCulture))
        Console.WriteLine(If(manager.GetString("greeting", CultureInfo.InvariantCulture), "<missing>"))
        manager.IgnoreCase = True
        Console.WriteLine(manager.GetString("greeting", CultureInfo.InvariantCulture))
        manager.ReleaseAllResources()
        Console.WriteLine(Labels.Greeting)
    End Sub
End Class

Public Class Strings
End Class
