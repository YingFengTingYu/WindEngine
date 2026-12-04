Imports System.Globalization
Imports System.Resources

Namespace My.Resources
    Friend Module Strings
        Private resourceMan As ResourceManager
        Private resourceCulture As CultureInfo

        Friend ReadOnly Property ResourceManager As ResourceManager
            Get
                If Object.ReferenceEquals(resourceMan, Nothing) Then
                    resourceMan = New ResourceManager("ResourceGuest.Strings", GetType(Strings).Assembly)
                End If
                Return resourceMan
            End Get
        End Property

        Friend Property Culture As CultureInfo
            Get
                Return resourceCulture
            End Get
            Set(value As CultureInfo)
                resourceCulture = value
            End Set
        End Property

        Friend ReadOnly Property Greeting As String
            Get
                Return ResourceManager.GetString("Greeting", resourceCulture)
            End Get
        End Property
    End Module
End Namespace
