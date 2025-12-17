# DLL Decompiler

A WPF C#/.NET application to decompile and view the structure of DLL files, including classes, methods, properties, fields, and events.

## Features

- **Support for .NET Managed Assemblies**: View all types, methods, properties, fields, events, and constructors in C#, VB.NET, and F# DLLs
- **Support for Native C/C++ DLLs**: View exported functions from native Windows DLLs
- **Tree View Navigation**: Browse assembly structure with hierarchical namespace/type organization
- **Detailed Member Information**: View signatures, access modifiers, and attributes for all members
- **User-Friendly Interface**: Modern WPF UI with expand/collapse functionality and search

## Requirements

- Windows 10/11
- .NET 8.0 Runtime or later

## Building from Source

```bash
cd DllDecompiler
dotnet restore
dotnet build
```

## Running the Application

```bash
cd DllDecompiler
dotnet run
```

Or build and run the executable directly:

```bash
dotnet build -c Release
./DllDecompiler/bin/Release/net8.0-windows/DllDecompiler.exe
```

## Usage

1. Launch the application
2. Click **File → Open DLL** or the **📂 Open DLL** button in the toolbar
3. Select a `.dll` or `.exe` file to analyze
4. Browse the assembly structure in the left panel
5. Click on any item to view its details in the right panel

## Supported File Types

| Type | Description |
|------|-------------|
| .NET Assemblies | C#, VB.NET, F# compiled DLLs and EXEs |
| Native DLLs | C/C++ compiled DLLs (exported functions only) |

## Screenshots

The application displays:
- Assembly metadata (name, version, references)
- Namespaces and types organized hierarchically
- Members categorized by type (fields, properties, events, constructors, methods)
- Access modifiers indicated by colored icons (🟢 public, 🟡 protected/internal, 🔴 private)

## Technical Details

The application uses:
- **System.Reflection.MetadataLoadContext** for safe loading and inspection of .NET assemblies without executing code
- **PE/COFF parsing** for reading export tables from native DLLs

## License

MIT License