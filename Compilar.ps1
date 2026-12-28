# Vuelve a crear "Explorador local.exe" con el compilador que trae Windows.
Set-Location $PSScriptRoot
$md = "$env:WINDIR\System32\WinMetadata"
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$net\csc.exe" /nologo /codepage:65001 /platform:x64 /target:winexe /optimize+ "/out:Explorador local.exe" "/lib:$net\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll "/r:$net\System.Xaml.dll" "/r:$net\System.Runtime.WindowsRuntime.dll" "/r:$net\System.Runtime.dll" "/r:$net\System.Runtime.InteropServices.WindowsRuntime.dll" "/r:$md\Windows.Foundation.winmd" "/r:$md\Windows.Storage.winmd" "/r:$md\Windows.Data.winmd" /win32icon:Icono.ico /res:Interfaz.xaml Nucleo.cs Indice.cs Comprimidos.cs Previa.cs Renombrar.cs Reemplazar.cs Windows.cs Vista.cs Ventana.cs
