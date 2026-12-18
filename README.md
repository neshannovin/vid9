# Batch Video Studio 2.1.0 (Native Windows Portable)

Native Windows batch video replacement application built with C# / WPF on .NET 10. It preserves the upper portion of each source video and replaces the lower region with a user-provided clip.

See [README_FA.md](README_FA.md) for Persian usage instructions and [DIAGNOSTICS_FA.md](DIAGNOSTICS_FA.md) for launch troubleshooting.

## Build on GitHub

Push this repository to `main` or run the **Build Portable Windows App** workflow manually. The workflow:

1. Restores and tests the .NET solution.
2. Publishes a self-contained `win-x64` WPF application.
3. Downloads the FFmpeg Essentials build and copies the complete `bin` directory (including runtime DLLs) into `tools/`.
4. Runs `ffmpeg -version` and `ffprobe -version` checks.
5. Runs the WPF app with `--smoke-test` and fails the build if the main window does not load.
6. Produces only `BatchVideoStudio-Portable-Windows-x64.zip`.

Download the artifact named `BatchVideoStudio-Portable-Windows-x64`, extract it fully, and run `BatchVideoStudio.exe`. The portable folder must remain intact because FFmpeg is in its `tools` subfolder.

## Local build (Windows + .NET 10 SDK)

```powershell
dotnet restore BatchVideoStudio.sln
dotnet test tests/BatchVideoStudio.Core.Tests/BatchVideoStudio.Core.Tests.csproj -c Release
dotnet publish src/BatchVideoStudio.App/BatchVideoStudio.App.csproj -c Release -r win-x64 --self-contained true -p:UseAppHost=true -o artifacts/publish
```

Copy the complete FFmpeg Windows `bin` directory to `artifacts/publish/tools/` before running the app. Do not copy only `ffmpeg.exe` and `ffprobe.exe`; their DLL dependencies must be beside them.
