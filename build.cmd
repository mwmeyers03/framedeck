@echo off
setlocal
cd /d "%~dp0"
set "target=/target:winexe /win32icon:FrameDeck.ico /out:FrameDeck.exe"
if /i "%~1"=="test" set "target=/target:exe /define:FRAMEDECK_TEST /main:BenchTests /out:FrameDeck.Tests.exe BenchTests.cs LichiiPortTests.cs LichiiStockTests.cs PlayHomeTests.cs PlayProbeTests.cs PerformanceJournalTests.cs HealthRepairTests.cs ProfileSurveyTests.cs SessionHistoryTests.cs DiscoveryTests.cs RebirthTests.cs JsonPreferenceTests.cs XmlPreferenceTests.cs IniPreferenceTests.cs StructuredFallbackTests.cs PlayGuardTests.cs WatchGuideTests.cs PostPlayTests.cs SettingsSweepTests.cs LauncherIndexTests.cs RendererTests.cs ScalingTests.cs ScalingChoiceTests.cs SharedScalingTests.cs RecompTests.cs MonitorHealthTests.cs HardwareTests.cs DisplayTests.cs TrialOutputTests.cs LongshotTests.cs GamePlayTests.cs CaptureTests.cs GameArtTests.cs LauncherPlayTests.cs FrameReportTests.cs"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll %target% FrameDeck.cs Catalog.cs Library.cs Timing.cs Benchmark.cs Lossless.cs Encore.cs RuntimeSet.cs RuntimePlan.cs ReviewedRuntime.cs GameFrameSettings.cs GraphicsSwitch.cs MissingPreference.cs Rebirth.cs JsonPreference.cs XmlPreference.cs IniPreference.cs GenerationRequest.cs GenerationCheck.cs Router.cs Live.cs Neural.cs Compare.cs AutoNR.cs Quality.cs LoadMeter.cs LiveTrial.cs Graphics.cs Renderers.cs Lichii.cs LichiiBuild.cs LichiiCurrent.cs LichiiPorts.cs LichiiStock.cs /r:System.Security.dll /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll /r:System.Management.dll /r:System.Xaml.dll /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsFormsIntegration.dll" /resource:Studio.xaml,Studio.xaml Studio.cs LibraryHealth.cs HealthRepair.cs ProfileSurvey.cs Design.cs FlowDialog.cs GameArt.cs SetupView.cs FrameReport.cs CaptureBoard.cs Dashboard.cs TimingPreview.cs Insights.cs SessionHistory.cs OffWindow.cs HistoryView.cs Discovery.cs InstallWatch.cs PlayGuard.cs WatchProgress.cs WatchGuide.cs PostPlay.cs SettingsSweep.cs AutoWatch.cs Desktop.cs EpicLibrary.cs LauncherIndex.cs OtherStores.cs RendererWatch.cs WindowRestore.cs Scaling.cs ScalingChoice.cs SharedScaling.cs SharedReview.cs AdaptiveCoverage.cs Recomp.cs Astral.cs RecompSession.cs MonitorHealth.cs Hardware.cs TrialOutput.cs Longshot.cs GamePlay.cs PlayHome.cs PlayShelf.cs LaunchActivity.cs PerformanceJournal.cs PerformanceView.cs LaunchPadApps.cs
if errorlevel 1 (
  echo Build failed. Check that Windows includes .NET Framework 4.x.
  echo Check the compiler errors above.
  exit /b 1
)
if /i "%~1"=="test" goto tests
echo Built FrameDeck.exe. Open it as a standard user.
exit /b 0

:tests
FrameDeck.Tests.exe %2
exit /b %errorlevel%
