using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Mod;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace HEVSuitMod.Server;

public record ModMetadata : IModMetadata
{
	public string ModGuid { get; init; } = "com.Landonk89.hevsuitmod.server";
	public string Name { get; init; } = "HEV Suit (Server)";
	public string Author { get; init; } = "Landonk89";
	public List<string> Contributors { get; init; }
	public Version Version { get; init; } = new("0.2.0");
	public Range SptVersion { get; init; } = new("~5.0.0");
	public List<string> Incompatibilities { get; init; }
	public Dictionary<string, Range> ModDependencies { get; init; } = new()
	{
		// WTT Common Lib 4.0.0 is the SPT 5.0 line; 3.x targets SPT 4.1.
		{ "com.wtt.commonlib", new Range("~4.0.0") },
	};
	public string Url { get; init; } = "https://github.com/landonk89/HEVSuitMod";
	public string License { get; init; } = "MIT";
	public bool HasPrepatcher { get; init; }
}

/// <summary>
/// Registers the HEV suit custom item (db/CustomItems/hevsuit.json, a Strandhogg
/// rig clone) through WTT Common Lib. Runs at GameCallbacks, after the server
/// database is loaded and before trader/handbook callbacks.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.GameCallbacks)]
public class HevSuitServerMod(WTTServerCommonLib.WTTServerCommonLib wttCommonLib) : IOnLoad
{
	public Task OnLoadAsync(CancellationToken cancellationToken)
	{
		return wttCommonLib.CustomItemServiceExtended.CreateCustomItems(Assembly.GetExecutingAssembly());
	}
}