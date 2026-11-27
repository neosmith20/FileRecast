# CodeCheck

Static checks for the File Converter repository. They complement the real Windows build done by the continuous integration
(`.github/workflows/build.yml`) and run on any operating system with the .NET SDK (8 or later):

```
dotnet run -c Release --project Tools/CodeCheck -- .
```

What is checked:

- **C# syntax**: every `.cs` file is parsed as C# 7.3, the language version used by the .NET Framework 4.8 projects
  (newer syntax would not compile on the build machine).
- **XML files**: `.xaml`, `.resx`, `.csproj`, `.wxs`, `.xml` and `.config` files are well formed.
- **Project items**: the projects use the old MSBuild format, where a file that is not listed in the `.csproj` is silently ignored.
  Every `.cs`, `.xaml` and `.resx` file must be listed, and every listed file must exist.
- **Resources**: every `Resources.X` used by the code and the views exists, `Resources.Designer.cs` is in sync with `Resources.resx`,
  translation files are named `Resources.<culture>.resx` (otherwise they are never loaded) and do not use format placeholders
  that the code does not provide.
- **Default settings**: presets in `Settings.default.xml` use existing output types, setting keys and input extensions.
- **Installer**: no duplicated file ids or component GUIDs in `Product.wxs`, middleware binaries are present.
