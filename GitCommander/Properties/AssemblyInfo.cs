using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// General Information about an assembly is controlled through the following 
// set of attributes. Change these attribute values to modify the information
// associated with an assembly.
[assembly: InternalsVisibleTo("GitCommander.Tests")]
[assembly: AssemblyCopyright("Copyright ©  2017")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]

// Setting ComVisible to false makes the types in this assembly not visible 
// to COM components.  If you need to access a type in this assembly from 
// COM, set the ComVisible attribute to true on that type.
[assembly: ComVisible(false)]

// The following GUID is for the ID of the typelib if this project is exposed to COM
[assembly: Guid("b27247a7-fb34-41c9-ba20-22c758460d6e")]

public static class VersionInfo
{
	public static readonly string version = typeof(VersionInfo).Assembly.GetName().Version.ToString(3);
#if DEBUG
	public static readonly string versionType = version + "d";
#else
	public static readonly string versionType = version + "r";
#endif
}
