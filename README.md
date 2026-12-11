# Mouse Beyond Borders

Control your Android phone with your PC's keyboard and mouse over Wi-Fi, the way Mouse Without Borders lets you move between PCs: push the cursor off the edge of your monitor and it appears on the phone, with a real Android pointer and a real hardware keyboard (Turkish Q and every other layout work natively).

Status: early development. See `docs/superpowers/specs/` for the design and `docs/superpowers/plans/` for the current plan.

## Developer setup (Windows, no admin rights needed)

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-dev.ps1   # installs .NET 10, JDK 17, Android SDK, Gradle into %LOCALAPPDATA%\mbb-dev
. scripts\env.ps1                                                 # puts them on PATH for the current shell
dotnet test pc\MouseBeyondBorders.sln
```

## License

Apache-2.0
