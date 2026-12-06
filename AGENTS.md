# Repository instructions

## Implementation

- Use `ManiaMapAnalyzerOverlay.sln` and Avalonia. Keep business logic out of views and code-behind, and keep platform and analyzer integrations behind their existing boundaries.
- Follow `.editorconfig` and the [Microsoft C# coding conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions). Use four spaces, Allman braces, file-scoped namespaces, and `using` directives outside namespaces. Use `var` when the assigned type is obvious.
- Catch exceptions you can handle, log them with the application logger, and surface actionable failures to the user.
- Keep editable web assets in dedicated files and maintain English and Russian UI localization. Update the preset documentation in `README.md` with any change to the preset workflow or contract.
- Windows is the primary platform. Isolate Windows-specific code and preserve existing Linux and macOS paths.

## Verification

- Review the complete task diff. For source, test, or packaging changes, run the relevant tests and build. For C# changes, run these commands from the repository root.

  ```text
  dotnet format ManiaMapAnalyzerOverlay.sln --no-restore
  dotnet build ManiaMapAnalyzerOverlay.sln --configuration Release --no-restore --nologo
  dotnet test ManiaMapAnalyzerOverlay.sln --configuration Release --no-build --nologo
  ```

- Leave desktop interaction testing to the user unless explicitly requested. Provide the rebuilt artifact and identify behavior that still needs a manual check.

## Git and local data

- Preserve unrelated working tree changes. Stage only task files. Show the diff summary and wait for explicit confirmation before committing. Push, merge, tag, or publish only with explicit authorization.
- Keep downloaded tosu binaries, credentials, tokens, local settings, and generated user data out of Git.
