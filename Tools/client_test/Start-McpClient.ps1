<#
.SYNOPSIS
  Launch a local s&box client that joins the editor's hosted game and can be driven over MCP.

.DESCRIPTION
  Client-only bugs need a real joined client (KNOWLEDGE [networking]): the automated suites drive host-owned pawns.
  This starts the same process the sbox MCP's network_spawn_instance starts (sbox.exe -joinlocal +net_local_port N
  +instanceid N, the engine's addons/tools/Code/Editor/LocalInstances.cs) plus -mcp, so the client exposes the
  instance tools: run_csharp, instance_console_command, read_console.

  Order of use (one session holds the editor at a time, CLAUDE.md commandment 6; AGENTS "Testing a joined client"):
    1. Editor: open the scene and enter play (a playing editor already hosts).
    2. Here:   powershell -File Tools/client_test/Start-McpClient.ps1          (prints the client pid)
    3. Wait:   sbox-cli.exe --list until the pid shows (kind "game"), then instance_status until IsLoading is false.
    4. Client: from Git Bash (PowerShell strips JSON quotes):
         sbox-cli.exe --connect <pid> --call instance_console_command '{"command":"block 0.4 L"}'
         sbox-cli.exe --connect <pid> --call run_csharp '{"path":"<abs path to a .csx body>"}'
         sbox-cli.exe --connect <pid> --call read_console '{"limit":40,"filter":"[Parry"}'
       The client's own pawn is the one whose Network.IsOwner is true; console block / swing / input_hold act on it.
       Ready-made bodies: Tools/client_test/scripts/*.csx (host side through the editor, client side through --connect).
    5. Done: Stop-Process -Id <pid>, then stop play.

.PARAMETER Port
  The editor's net_local_port (engine default 55333; the editor console command net_local_port prints it).

.PARAMETER Fullscreen
  Run the client fullscreen instead of a 1280x720 window.
#>
param(
	[int] $Port = 55333,
	[switch] $Fullscreen
)

$ErrorActionPreference = 'Stop'

$engine = 'M:\SteamLibrary\steamapps\common\sbox'
if ( $env:SBOX_ENGINE ) { $engine = $env:SBOX_ENGINE }
$exe = Join-Path $engine 'sbox.exe'


$instanceId = @( Get-Process -Name sbox -ErrorAction SilentlyContinue ).Count + 1
$argv = @( '-joinlocal', '+net_local_port', "$Port", '+instanceid', "$instanceId", '-mcp' )
if ( -not $Fullscreen ) { $argv += @( '-sw', '-w', '1280', '-h', '720' ) }

$p = Start-Process -FilePath $exe -WorkingDirectory $engine -ArgumentList $argv -PassThru
Write-Output "client pid $($p.Id) (instance $instanceId, port $Port)"
Write-Output "drive it: sbox-cli.exe --connect $($p.Id) --call instance_console_command '{""command"":""status""}'"
