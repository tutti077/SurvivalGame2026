using Sandbox;

namespace Survival;

/// <summary>
/// Escape opens our menu, never the s&amp;box pause menu (Mark 2026-11-25: quit buttons there were hit by accident). Every
/// panel that wants Escape (our open menu, the build / cable pickers, name boxes, the arena / hub / time-trial menus) takes it
/// before or during the frame; whatever is left at the end of the frame opens the local pawn's settings page, where Quit
/// lives behind a confirmation. The engine opens its own menu only after the game frame, and only if the press is still
/// unclaimed — so with a local pawn it never opens. In editor play Shift+Escape is the editor's own pause and is not ours.
/// </summary>
public sealed class MenuEscapeSystem : GameObjectSystem
{
	public MenuEscapeSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 100000, Tick, "MenuEscape" );
	}

	void Tick()
	{
		if ( Scene is null || Scene.IsEditor || !Input.EscapePressed )
			return;

		foreach ( var menu in Scene.GetAllComponents<PlayerGameMenuController>() )
		{
			if ( !menu.IsValid() || !menu.IsLocalMenu )
				continue;

			Input.EscapePressed = false;
			menu.OpenFromEscape();
			return;
		}
	}
}
