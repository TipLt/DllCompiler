using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DllDecompiler;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    private string? _currentFilePath;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void OpenDll_Click(object sender, RoutedEventArgs e)
    {
        var openFileDialog = new OpenFileDialog
        {
            Filter = "DLL Files (*.dll)|*.dll|Executable Files (*.exe)|*.exe|All Files (*.*)|*.*",
            Title = "Select a DLL or EXE file to decompile"
        };

        if (openFileDialog.ShowDialog() == true)
        {
            LoadDll(openFileDialog.FileName);
        }
    }

    private void LoadDll(string filePath)
    {
        try
        {
            StatusText.Text = $"Loading: {filePath}...";
            AssemblyTreeView.ItemsSource = null;
            ClearDetails();

            _currentFilePath = filePath;
            CurrentFileLabel.Text = Path.GetFileName(filePath);

            // First, try to load as a managed .NET assembly
            if (TryLoadManagedAssembly(filePath, out var managedNodes))
            {
                AssemblyTreeView.ItemsSource = managedNodes;
                StatusText.Text = $"Loaded managed .NET assembly: {Path.GetFileName(filePath)}";
            }
            // If that fails, try to load as a native DLL
            else if (TryLoadNativeDll(filePath, out var nativeNodes))
            {
                AssemblyTreeView.ItemsSource = nativeNodes;
                StatusText.Text = $"Loaded native DLL: {Path.GetFileName(filePath)}";
            }
            else
            {
                StatusText.Text = "Failed to load the file. It may not be a valid DLL.";
                MessageBox.Show("Could not load the file as either a .NET assembly or a native DLL.",
                    "Load Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Error: {ex.Message}";
            MessageBox.Show($"Error loading file:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool TryLoadManagedAssembly(string filePath, out ObservableCollection<TreeNode> nodes)
    {
        nodes = new ObservableCollection<TreeNode>();
        
        try
        {
            // Use MetadataLoadContext for safer loading without executing code
            // Include common framework assembly paths for better compatibility
            var assemblyPaths = new List<string> { filePath };
            
            // Add runtime directory assemblies
            var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location);
            if (runtimeDirectory != null && Directory.Exists(runtimeDirectory))
            {
                assemblyPaths.AddRange(Directory.GetFiles(runtimeDirectory, "*.dll"));
            }
            
            // Add assembly directory assemblies
            var assemblyDirectory = Path.GetDirectoryName(filePath);
            if (assemblyDirectory != null && Directory.Exists(assemblyDirectory))
            {
                assemblyPaths.AddRange(Directory.GetFiles(assemblyDirectory, "*.dll"));
            }
            
            var resolver = new PathAssemblyResolver(assemblyPaths.Distinct());
            using var context = new MetadataLoadContext(resolver);
            var assembly = context.LoadFromAssemblyPath(filePath);
            
            var assemblyNode = new TreeNode
            {
                Name = assembly.GetName().Name ?? Path.GetFileName(filePath),
                FullName = assembly.FullName ?? filePath,
                Icon = "📦",
                NodeType = NodeType.Assembly,
                Data = assembly
            };

            // Group types by namespace
            var typesByNamespace = assembly.GetTypes()
                .GroupBy(t => t.Namespace ?? "(No Namespace)")
                .OrderBy(g => g.Key);

            foreach (var namespaceGroup in typesByNamespace)
            {
                var namespaceNode = new TreeNode
                {
                    Name = namespaceGroup.Key,
                    FullName = namespaceGroup.Key,
                    Icon = "📁",
                    NodeType = NodeType.Namespace
                };

                foreach (var type in namespaceGroup.OrderBy(t => t.Name))
                {
                    var typeNode = CreateTypeNode(type);
                    namespaceNode.Children.Add(typeNode);
                }

                assemblyNode.Children.Add(namespaceNode);
            }

            nodes.Add(assemblyNode);
            return true;
        }
        catch (BadImageFormatException)
        {
            // Not a valid .NET assembly
            return false;
        }
        catch (FileNotFoundException)
        {
            // File not found or dependency missing
            return false;
        }
        catch (FileLoadException)
        {
            // Could not load the assembly
            return false;
        }
    }

    private TreeNode CreateTypeNode(Type type)
    {
        string icon;
        if (type.IsInterface)
            icon = "🔷";
        else if (type.IsEnum)
            icon = "🔢";
        else if (type.IsValueType)
            icon = "📐";
        else if (type.IsClass && type.IsAbstract && type.IsSealed) // static class
            icon = "🔶";
        else if (type.IsClass)
            icon = "🔵";
        else
            icon = "❓";

        var typeNode = new TreeNode
        {
            Name = GetTypeName(type),
            FullName = type.FullName ?? type.Name,
            Icon = icon,
            NodeType = NodeType.Type,
            Data = type
        };

        // Add nested types
        try
        {
            var nestedTypes = type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            if (nestedTypes.Length > 0)
            {
                var nestedNode = new TreeNode { Name = "Nested Types", Icon = "📂", NodeType = NodeType.Category };
                foreach (var nestedType in nestedTypes.OrderBy(t => t.Name))
                {
                    nestedNode.Children.Add(CreateTypeNode(nestedType));
                }
                typeNode.Children.Add(nestedNode);
            }
        }
        catch { }

        // Add fields
        try
        {
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (fields.Length > 0)
            {
                var fieldsNode = new TreeNode { Name = "Fields", Icon = "📂", NodeType = NodeType.Category };
                foreach (var field in fields.OrderBy(f => f.Name))
                {
                    fieldsNode.Children.Add(new TreeNode
                    {
                        Name = field.Name,
                        FullName = $"{GetTypeName(field.FieldType)} {field.Name}",
                        Icon = field.IsPublic ? "🟢" : (field.IsPrivate ? "🔴" : "🟡"),
                        NodeType = NodeType.Field,
                        Data = field
                    });
                }
                typeNode.Children.Add(fieldsNode);
            }
        }
        catch { }

        // Add properties
        try
        {
            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (properties.Length > 0)
            {
                var propertiesNode = new TreeNode { Name = "Properties", Icon = "📂", NodeType = NodeType.Category };
                foreach (var prop in properties.OrderBy(p => p.Name))
                {
                    var getter = prop.GetGetMethod(true);
                    var setter = prop.GetSetMethod(true);
                    var accessIcon = (getter?.IsPublic ?? false) || (setter?.IsPublic ?? false) ? "🟢" : "🟡";
                    
                    propertiesNode.Children.Add(new TreeNode
                    {
                        Name = prop.Name,
                        FullName = $"{GetTypeName(prop.PropertyType)} {prop.Name}",
                        Icon = accessIcon,
                        NodeType = NodeType.Property,
                        Data = prop
                    });
                }
                typeNode.Children.Add(propertiesNode);
            }
        }
        catch { }

        // Add events
        try
        {
            var events = type.GetEvents(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (events.Length > 0)
            {
                var eventsNode = new TreeNode { Name = "Events", Icon = "📂", NodeType = NodeType.Category };
                foreach (var evt in events.OrderBy(e => e.Name))
                {
                    eventsNode.Children.Add(new TreeNode
                    {
                        Name = evt.Name,
                        FullName = $"event {GetTypeName(evt.EventHandlerType)} {evt.Name}",
                        Icon = "⚡",
                        NodeType = NodeType.Event,
                        Data = evt
                    });
                }
                typeNode.Children.Add(eventsNode);
            }
        }
        catch { }

        // Add constructors
        try
        {
            var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (constructors.Length > 0)
            {
                var ctorsNode = new TreeNode { Name = "Constructors", Icon = "📂", NodeType = NodeType.Category };
                foreach (var ctor in constructors)
                {
                    var parameters = string.Join(", ", ctor.GetParameters().Select(p => $"{GetTypeName(p.ParameterType)} {p.Name}"));
                    ctorsNode.Children.Add(new TreeNode
                    {
                        Name = $".ctor({parameters})",
                        FullName = ctor.ToString() ?? ".ctor",
                        Icon = ctor.IsPublic ? "🟢" : (ctor.IsPrivate ? "🔴" : "🟡"),
                        NodeType = NodeType.Constructor,
                        Data = ctor
                    });
                }
                typeNode.Children.Add(ctorsNode);
            }
        }
        catch { }

        // Add methods
        try
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => !m.IsSpecialName); // Exclude property getters/setters, event add/remove
            
            if (methods.Any())
            {
                var methodsNode = new TreeNode { Name = "Methods", Icon = "📂", NodeType = NodeType.Category };
                foreach (var method in methods.OrderBy(m => m.Name))
                {
                    var parameters = string.Join(", ", method.GetParameters().Select(p => $"{GetTypeName(p.ParameterType)} {p.Name}"));
                    methodsNode.Children.Add(new TreeNode
                    {
                        Name = $"{method.Name}({parameters})",
                        FullName = $"{GetTypeName(method.ReturnType)} {method.Name}({parameters})",
                        Icon = method.IsPublic ? "🟢" : (method.IsPrivate ? "🔴" : "🟡"),
                        NodeType = NodeType.Method,
                        Data = method
                    });
                }
                typeNode.Children.Add(methodsNode);
            }
        }
        catch { }

        return typeNode;
    }

    private static string GetTypeName(Type? type)
    {
        if (type == null) return "void";
        
        if (type.IsGenericType)
        {
            var baseName = type.Name;
            var backtickIndex = baseName.IndexOf('`');
            if (backtickIndex > 0)
                baseName = baseName[..backtickIndex];
            
            var genericArgs = string.Join(", ", type.GetGenericArguments().Select(GetTypeName));
            return $"{baseName}<{genericArgs}>";
        }
        
        return type.Name switch
        {
            "Void" => "void",
            "Int32" => "int",
            "Int64" => "long",
            "Int16" => "short",
            "Byte" => "byte",
            "Boolean" => "bool",
            "String" => "string",
            "Object" => "object",
            "Double" => "double",
            "Single" => "float",
            "Decimal" => "decimal",
            "Char" => "char",
            _ => type.Name
        };
    }

    private bool TryLoadNativeDll(string filePath, out ObservableCollection<TreeNode> nodes)
    {
        nodes = new ObservableCollection<TreeNode>();
        
        try
        {
            var exports = NativeDllReader.GetExports(filePath);
            if (exports == null || exports.Count == 0)
                return false;

            var assemblyNode = new TreeNode
            {
                Name = Path.GetFileName(filePath),
                FullName = filePath,
                Icon = "📦",
                NodeType = NodeType.Assembly,
                Data = new NativeDllInfo { FilePath = filePath, IsNative = true }
            };

            var exportsNode = new TreeNode
            {
                Name = "Exports",
                Icon = "📂",
                NodeType = NodeType.Category
            };

            foreach (var export in exports.OrderBy(e => e.Name))
            {
                exportsNode.Children.Add(new TreeNode
                {
                    Name = export.Name,
                    FullName = $"Ordinal: {export.Ordinal}, Address: 0x{export.Address:X8}",
                    Icon = "🔧",
                    NodeType = NodeType.NativeExport,
                    Data = export
                });
            }

            assemblyNode.Children.Add(exportsNode);
            nodes.Add(assemblyNode);
            return true;
        }
        catch (IOException)
        {
            // File read error
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // Access denied
            return false;
        }
    }

    private void AssemblyTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeNode node)
        {
            UpdateDetails(node);
        }
    }

    private void UpdateDetails(TreeNode node)
    {
        DetailType.Text = node.NodeType.ToString();
        DetailName.Text = node.Name;
        DetailFullName.Text = node.FullName;

        var sb = new StringBuilder();

        switch (node.NodeType)
        {
            case NodeType.Assembly:
                if (node.Data is Assembly assembly)
                {
                    DetailAttributes.Text = "";
                    sb.AppendLine($"Assembly: {assembly.GetName().Name}");
                    sb.AppendLine($"Version: {assembly.GetName().Version}");
                    sb.AppendLine($"Culture: {assembly.GetName().CultureName ?? "neutral"}");
                    sb.AppendLine($"Public Key Token: {BitConverter.ToString(assembly.GetName().GetPublicKeyToken() ?? Array.Empty<byte>()).Replace("-", "").ToLowerInvariant()}");
                    sb.AppendLine();
                    sb.AppendLine("Referenced Assemblies:");
                    foreach (var refAsm in assembly.GetReferencedAssemblies().OrderBy(a => a.Name))
                    {
                        sb.AppendLine($"  - {refAsm.Name} ({refAsm.Version})");
                    }
                }
                else if (node.Data is NativeDllInfo nativeInfo)
                {
                    DetailAttributes.Text = "Native DLL";
                    sb.AppendLine($"Native DLL: {Path.GetFileName(nativeInfo.FilePath)}");
                    sb.AppendLine($"Path: {nativeInfo.FilePath}");
                    sb.AppendLine();
                    sb.AppendLine("This is a native C/C++ DLL.");
                    sb.AppendLine("Only exported functions are available for viewing.");
                }
                break;

            case NodeType.Type:
                if (node.Data is Type type)
                {
                    var attrs = new List<string>();
                    if (type.IsPublic) attrs.Add("public");
                    if (type.IsNotPublic) attrs.Add("internal");
                    if (type.IsAbstract && !type.IsInterface) attrs.Add("abstract");
                    if (type.IsSealed && !type.IsValueType) attrs.Add("sealed");
                    if (type.IsInterface) attrs.Add("interface");
                    else if (type.IsEnum) attrs.Add("enum");
                    else if (type.IsValueType) attrs.Add("struct");
                    else attrs.Add("class");
                    
                    DetailAttributes.Text = string.Join(" ", attrs);

                    sb.AppendLine(GetTypeDeclaration(type));
                    sb.AppendLine();
                    
                    if (type.BaseType != null && type.BaseType.FullName != "System.Object" && type.BaseType.FullName != "System.ValueType" && type.BaseType.FullName != "System.Enum")
                    {
                        sb.AppendLine($"Base Type: {GetTypeName(type.BaseType)}");
                    }
                    
                    var interfaces = type.GetInterfaces();
                    if (interfaces.Length > 0)
                    {
                        sb.AppendLine("Implements:");
                        foreach (var iface in interfaces.OrderBy(i => i.Name))
                        {
                            sb.AppendLine($"  - {GetTypeName(iface)}");
                        }
                    }
                }
                break;

            case NodeType.Method:
                if (node.Data is MethodInfo method)
                {
                    var attrs = GetMethodAttributes(method);
                    DetailAttributes.Text = string.Join(" ", attrs);
                    sb.AppendLine(GetMethodSignature(method));
                    
                    var parameters = method.GetParameters();
                    if (parameters.Length > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("Parameters:");
                        foreach (var param in parameters)
                        {
                            sb.AppendLine($"  {GetTypeName(param.ParameterType)} {param.Name}");
                            if (param.HasDefaultValue)
                                sb.AppendLine($"    Default: {param.DefaultValue ?? "null"}");
                        }
                    }
                }
                break;

            case NodeType.Constructor:
                if (node.Data is ConstructorInfo ctor)
                {
                    var attrs = new List<string>();
                    if (ctor.IsPublic) attrs.Add("public");
                    else if (ctor.IsPrivate) attrs.Add("private");
                    else if (ctor.IsFamily) attrs.Add("protected");
                    else if (ctor.IsAssembly) attrs.Add("internal");
                    if (ctor.IsStatic) attrs.Add("static");
                    
                    DetailAttributes.Text = string.Join(" ", attrs);
                    sb.AppendLine(GetConstructorSignature(ctor));
                }
                break;

            case NodeType.Property:
                if (node.Data is PropertyInfo prop)
                {
                    DetailAttributes.Text = "";
                    sb.AppendLine(GetPropertySignature(prop));
                }
                break;

            case NodeType.Field:
                if (node.Data is FieldInfo field)
                {
                    var attrs = new List<string>();
                    if (field.IsPublic) attrs.Add("public");
                    else if (field.IsPrivate) attrs.Add("private");
                    else if (field.IsFamily) attrs.Add("protected");
                    else if (field.IsAssembly) attrs.Add("internal");
                    if (field.IsStatic) attrs.Add("static");
                    if (field.IsInitOnly) attrs.Add("readonly");
                    if (field.IsLiteral) attrs.Add("const");
                    
                    DetailAttributes.Text = string.Join(" ", attrs);
                    sb.AppendLine($"{string.Join(" ", attrs)} {GetTypeName(field.FieldType)} {field.Name};");
                    
                    if (field.IsLiteral)
                    {
                        try
                        {
                            var value = field.GetRawConstantValue();
                            sb.AppendLine($"\nConstant Value: {value}");
                        }
                        catch { }
                    }
                }
                break;

            case NodeType.Event:
                if (node.Data is EventInfo evt)
                {
                    DetailAttributes.Text = "";
                    sb.AppendLine($"event {GetTypeName(evt.EventHandlerType)} {evt.Name};");
                }
                break;

            case NodeType.NativeExport:
                if (node.Data is NativeExport export)
                {
                    DetailAttributes.Text = "Native Export";
                    sb.AppendLine($"Function Name: {export.Name}");
                    sb.AppendLine($"Ordinal: {export.Ordinal}");
                    sb.AppendLine($"Address: 0x{export.Address:X8}");
                    sb.AppendLine();
                    sb.AppendLine("Note: This is a native function export.");
                    sb.AppendLine("Function signature cannot be determined from the DLL alone.");
                }
                break;

            default:
                DetailAttributes.Text = "";
                break;
        }

        DetailTextBox.Text = sb.ToString();
    }

    private static string GetTypeDeclaration(Type type)
    {
        var sb = new StringBuilder();
        
        if (type.IsPublic) sb.Append("public ");
        if (type.IsNotPublic) sb.Append("internal ");
        if (type.IsAbstract && type.IsSealed) sb.Append("static ");
        else if (type.IsAbstract && !type.IsInterface) sb.Append("abstract ");
        else if (type.IsSealed && !type.IsValueType && !type.IsEnum) sb.Append("sealed ");
        
        if (type.IsInterface) sb.Append("interface ");
        else if (type.IsEnum) sb.Append("enum ");
        else if (type.IsValueType && !type.IsEnum) sb.Append("struct ");
        else sb.Append("class ");
        
        sb.Append(GetTypeName(type));
        
        return sb.ToString();
    }

    private static List<string> GetMethodAttributes(MethodInfo method)
    {
        var attrs = new List<string>();
        if (method.IsPublic) attrs.Add("public");
        else if (method.IsPrivate) attrs.Add("private");
        else if (method.IsFamily) attrs.Add("protected");
        else if (method.IsAssembly) attrs.Add("internal");
        else if (method.IsFamilyOrAssembly) attrs.Add("protected internal");
        
        if (method.IsStatic) attrs.Add("static");
        if (method.IsVirtual && !method.IsAbstract) attrs.Add("virtual");
        if (method.IsAbstract) attrs.Add("abstract");
        if (method.IsFinal && method.IsVirtual) attrs.Add("sealed");
        
        return attrs;
    }

    private static string GetMethodSignature(MethodInfo method)
    {
        var sb = new StringBuilder();
        var attrs = GetMethodAttributes(method);
        
        sb.Append(string.Join(" ", attrs));
        sb.Append(" ");
        sb.Append(GetTypeName(method.ReturnType));
        sb.Append(" ");
        sb.Append(method.Name);
        
        if (method.IsGenericMethod)
        {
            sb.Append("<");
            sb.Append(string.Join(", ", method.GetGenericArguments().Select(a => a.Name)));
            sb.Append(">");
        }
        
        sb.Append("(");
        sb.Append(string.Join(", ", method.GetParameters().Select(p => $"{GetTypeName(p.ParameterType)} {p.Name}")));
        sb.Append(")");
        
        return sb.ToString();
    }

    private static string GetConstructorSignature(ConstructorInfo ctor)
    {
        var sb = new StringBuilder();
        
        if (ctor.IsPublic) sb.Append("public ");
        else if (ctor.IsPrivate) sb.Append("private ");
        else if (ctor.IsFamily) sb.Append("protected ");
        else if (ctor.IsAssembly) sb.Append("internal ");
        
        sb.Append(ctor.DeclaringType?.Name ?? ".ctor");
        sb.Append("(");
        sb.Append(string.Join(", ", ctor.GetParameters().Select(p => $"{GetTypeName(p.ParameterType)} {p.Name}")));
        sb.Append(")");
        
        return sb.ToString();
    }

    private static string GetPropertySignature(PropertyInfo prop)
    {
        var sb = new StringBuilder();
        var getter = prop.GetGetMethod(true);
        var setter = prop.GetSetMethod(true);
        
        // Determine overall visibility
        var getterPublic = getter?.IsPublic ?? false;
        var setterPublic = setter?.IsPublic ?? false;
        
        if (getterPublic || setterPublic) sb.Append("public ");
        else sb.Append("private ");
        
        if (getter?.IsStatic ?? setter?.IsStatic ?? false) sb.Append("static ");
        if (getter?.IsVirtual ?? setter?.IsVirtual ?? false) sb.Append("virtual ");
        
        sb.Append(GetTypeName(prop.PropertyType));
        sb.Append(" ");
        sb.Append(prop.Name);
        sb.Append(" { ");
        
        if (getter != null) sb.Append("get; ");
        if (setter != null) sb.Append("set; ");
        
        sb.Append("}");
        
        return sb.ToString();
    }

    private void ClearDetails()
    {
        DetailType.Text = "";
        DetailName.Text = "";
        DetailFullName.Text = "";
        DetailAttributes.Text = "";
        DetailTextBox.Text = "";
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ExpandAll_Click(object sender, RoutedEventArgs e)
    {
        SetTreeViewItemsExpansion(AssemblyTreeView, true);
    }

    private void CollapseAll_Click(object sender, RoutedEventArgs e)
    {
        SetTreeViewItemsExpansion(AssemblyTreeView, false);
    }

    private static void SetTreeViewItemsExpansion(ItemsControl control, bool expand)
    {
        foreach (var item in control.Items)
        {
            if (control.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem tvi)
            {
                tvi.IsExpanded = expand;
                SetTreeViewItemsExpansion(tvi, expand);
            }
        }
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            "DLL Decompiler\n\n" +
            "A tool to view classes and methods in DLL files.\n\n" +
            "Supports:\n" +
            "• .NET managed assemblies (C#, VB.NET, F#)\n" +
            "• Native C/C++ DLLs (exported functions only)\n\n" +
            "Version 1.0",
            "About DLL Decompiler",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}

/// <summary>
/// Represents a node in the assembly tree view
/// </summary>
public class TreeNode
{
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Icon { get; set; } = "";
    public NodeType NodeType { get; set; }
    public object? Data { get; set; }
    public ObservableCollection<TreeNode> Children { get; set; } = new();
}

public enum NodeType
{
    Assembly,
    Namespace,
    Category,
    Type,
    Method,
    Constructor,
    Property,
    Field,
    Event,
    NativeExport
}

public class NativeDllInfo
{
    public string FilePath { get; set; } = "";
    public bool IsNative { get; set; }
}

public class NativeExport
{
    public string Name { get; set; } = "";
    public int Ordinal { get; set; }
    public uint Address { get; set; }
}

/// <summary>
/// Helper class to read exports from native DLLs
/// </summary>
public static class NativeDllReader
{
    public static List<NativeExport>? GetExports(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read);
            using var reader = new BinaryReader(stream);

            // Read DOS header
            if (reader.ReadUInt16() != 0x5A4D) // "MZ"
                return null;

            // Move to PE header offset
            stream.Seek(60, SeekOrigin.Begin);
            var peHeaderOffset = reader.ReadInt32();

            // Read PE signature
            stream.Seek(peHeaderOffset, SeekOrigin.Begin);
            if (reader.ReadUInt32() != 0x00004550) // "PE\0\0"
                return null;

            // Read COFF header
            var machine = reader.ReadUInt16();
            var numberOfSections = reader.ReadUInt16();
            reader.ReadUInt32(); // TimeDateStamp
            reader.ReadUInt32(); // PointerToSymbolTable
            reader.ReadUInt32(); // NumberOfSymbols
            var sizeOfOptionalHeader = reader.ReadUInt16();
            reader.ReadUInt16(); // Characteristics

            if (sizeOfOptionalHeader == 0)
                return null;

            // Read Optional Header magic
            var optionalHeaderStart = stream.Position;
            var magic = reader.ReadUInt16();
            bool is64Bit = magic == 0x20b;

            // Navigate to export directory RVA
            stream.Seek(optionalHeaderStart + (is64Bit ? 112 : 96), SeekOrigin.Begin);
            var exportDirectoryRva = reader.ReadUInt32();
            var exportDirectorySize = reader.ReadUInt32();

            if (exportDirectoryRva == 0)
                return new List<NativeExport>(); // No exports

            // Read section headers to find export section
            stream.Seek(optionalHeaderStart + sizeOfOptionalHeader, SeekOrigin.Begin);
            
            uint exportFileOffset = 0;
            for (int i = 0; i < numberOfSections; i++)
            {
                var sectionName = reader.ReadBytes(8);
                var virtualSize = reader.ReadUInt32();
                var virtualAddress = reader.ReadUInt32();
                var sizeOfRawData = reader.ReadUInt32();
                var pointerToRawData = reader.ReadUInt32();
                reader.ReadBytes(16); // Skip remaining section header fields

                if (exportDirectoryRva >= virtualAddress && exportDirectoryRva < virtualAddress + virtualSize)
                {
                    exportFileOffset = pointerToRawData + (exportDirectoryRva - virtualAddress);
                    break;
                }
            }

            if (exportFileOffset == 0)
                return new List<NativeExport>();

            // Read export directory
            stream.Seek(exportFileOffset, SeekOrigin.Begin);
            reader.ReadUInt32(); // Characteristics
            reader.ReadUInt32(); // TimeDateStamp
            reader.ReadUInt16(); // MajorVersion
            reader.ReadUInt16(); // MinorVersion
            var nameRva = reader.ReadUInt32();
            var ordinalBase = reader.ReadUInt32();
            var numberOfFunctions = reader.ReadUInt32();
            var numberOfNames = reader.ReadUInt32();
            var addressOfFunctions = reader.ReadUInt32();
            var addressOfNames = reader.ReadUInt32();
            var addressOfNameOrdinals = reader.ReadUInt32();

            var exports = new List<NativeExport>();

            // Read function names and addresses
            for (uint i = 0; i < numberOfNames; i++)
            {
                // Read name RVA
                stream.Seek(RvaToFileOffset(stream, addressOfNames + i * 4, numberOfSections, (uint)(optionalHeaderStart + sizeOfOptionalHeader)), SeekOrigin.Begin);
                var nameRvaValue = reader.ReadUInt32();

                // Read name
                stream.Seek(RvaToFileOffset(stream, nameRvaValue, numberOfSections, (uint)(optionalHeaderStart + sizeOfOptionalHeader)), SeekOrigin.Begin);
                var name = ReadNullTerminatedString(reader);

                // Read ordinal
                stream.Seek(RvaToFileOffset(stream, addressOfNameOrdinals + i * 2, numberOfSections, (uint)(optionalHeaderStart + sizeOfOptionalHeader)), SeekOrigin.Begin);
                var ordinal = reader.ReadUInt16();

                // Read function address
                stream.Seek(RvaToFileOffset(stream, addressOfFunctions + (uint)(ordinal * 4), numberOfSections, (uint)(optionalHeaderStart + sizeOfOptionalHeader)), SeekOrigin.Begin);
                var functionAddress = reader.ReadUInt32();

                exports.Add(new NativeExport
                {
                    Name = name,
                    Ordinal = (int)(ordinal + ordinalBase),
                    Address = functionAddress
                });
            }

            return exports;
        }
        catch (EndOfStreamException)
        {
            // Unexpected end of file during parsing
            return null;
        }
        catch (IOException)
        {
            // File read error
            return null;
        }
    }

    private static long RvaToFileOffset(Stream stream, uint rva, int numberOfSections, uint sectionHeadersOffset)
    {
        var currentPos = stream.Position;
        stream.Seek(sectionHeadersOffset, SeekOrigin.Begin);
        using var reader = new BinaryReader(stream, Encoding.Default, leaveOpen: true);

        for (int i = 0; i < numberOfSections; i++)
        {
            reader.ReadBytes(8); // Section name
            var virtualSize = reader.ReadUInt32();
            var virtualAddress = reader.ReadUInt32();
            var sizeOfRawData = reader.ReadUInt32();
            var pointerToRawData = reader.ReadUInt32();
            reader.ReadBytes(16);

            if (rva >= virtualAddress && rva < virtualAddress + virtualSize)
            {
                stream.Seek(currentPos, SeekOrigin.Begin);
                return pointerToRawData + (rva - virtualAddress);
            }
        }

        stream.Seek(currentPos, SeekOrigin.Begin);
        return rva;
    }

    private static string ReadNullTerminatedString(BinaryReader reader)
    {
        var sb = new StringBuilder();
        char c;
        while ((c = (char)reader.ReadByte()) != '\0')
        {
            sb.Append(c);
        }
        return sb.ToString();
    }
}