@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /target:winexe /out:FrameDeck.exe FrameDeck.cs Catalog.cs Library.cs Timing.cs Benchmark.cs Lossless.cs Encore.cs RuntimeSet.cs Router.cs Live.cs Neural.cs Compare.cs AutoNR.cs Quality.cs LoadMeter.cs LiveTrial.cs Graphics.cs Renderers.cs /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll /r:System.Management.dll
if errorlevel 1 (
  echo Build failed. Check that Windows includes .NET Framework 4.x.
  pause
  exit /b 1
)
echo Built FrameDeck.exe. Open it as a standard user.
