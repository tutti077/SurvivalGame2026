namespace Editor;

/// <summary>
/// Editor side of <see cref="MeleeArcDesignCatalog"/>: writes the attack path designs edited on a
/// <see cref="WeaponDesign"/> during play to <c>Assets/data/melee_arc_designs.json</c> in the project, so they survive
/// the end of play without a scene save (game code cannot write into the project). Hooked in through
/// <see cref="MeleeArcDesignCatalog.ProjectWriter"/>; the frame check is one null test and re-hooks after a hotload.
/// </summary>
public static class MeleeArcDesignProjectWriter
{
	[EditorEvent.Frame]
	static void Hook()
	{
		if ( MeleeArcDesignCatalog.ProjectWriter is null )
			MeleeArcDesignCatalog.ProjectWriter = Write;
	}

	static void Write( string json )
	{
		var root = Project.Current?.RootDirectory is { Exists: true } dir ? dir.FullName : Directory.GetCurrentDirectory();
		var folder = Path.Combine( root, "Assets", "data" );
		Directory.CreateDirectory( folder );
		File.WriteAllText( Path.Combine( folder, "melee_arc_designs.json" ), json );
	}
}
