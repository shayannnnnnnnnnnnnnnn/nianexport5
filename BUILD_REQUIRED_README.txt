NianExport v2.2 - SOURCE PACKAGE (NOT BUILT)

This package contains the v2.2 source changes only. NianExport.exe was NOT built here, because the
build environment had no .NET SDK and no network access. The old v2.1 EXE is intentionally NOT included.

To get the real EXE on a Windows PC with the .NET 8 SDK:
  1) Extract this folder.
  2) Run Build_NianExport_v2.2.cmd  ->  publish\NianExport.exe (self-contained, single file, win-x64, like v2.1)
  3) Copy README_FA.txt next to the EXE and zip as NianExport_v2.2.zip.
Optional: dotnet run --project source\tests\Integration (integration tests with a simulated SOLIDWORKS).
