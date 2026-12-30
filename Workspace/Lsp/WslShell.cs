namespace GitWorkspace.Lsp;

internal static class WslShell
{
    // Run the user Bash setup with no access to the protocol stream, then remove
    // Windows drive mounts from PATH. WSL otherwise appends Windows executables.
    internal const string Setup = """
wsl_start_dir=$PWD
filter_wsl_path() {
  local clean_path= entry translated
  local -a path_entries
  IFS=: read -r -a path_entries <<< "$PATH"
  for entry in "${path_entries[@]}"; do
    case "$entry" in /*) ;; *) continue ;; esac
    translated=$(/usr/bin/wslpath -w "$entry" 2>/dev/null) || continue
    case "$translated" in [a-zA-Z]:\\*) continue ;; esac
    if [ -z "$clean_path" ]; then clean_path=$entry; else clean_path="$clean_path:$entry"; fi
  done
  PATH=$clean_path; export PATH
}
filter_wsl_path
if [ -r "$HOME/.bashrc" ]; then . "$HOME/.bashrc" </dev/null >&2; fi
cd -- "$wsl_start_dir" || exit 1
PATH="$HOME/.local/bin:$HOME/go/bin:$HOME/.cargo/bin:$HOME/.dotnet/tools:$PATH"
filter_wsl_path
""";

    internal static readonly string Discover = (Setup + "\n" + """
configured=$1; shift
if [ "$configured" != "-" ]; then
  if [ -x "$configured" ] && [ -f "$configured" ]; then printf '%s\n' "$configured"; exit 0; fi
  printf 'Configured WSL language server is not executable: %s\n' "$configured" >&2; exit 2
fi
for name in "$@"; do
  for dir in .venv/bin venv/bin node_modules/.bin; do
    candidate="$PWD/$dir/$name"
    if [ -f "$candidate" ] && [ -x "$candidate" ]; then
      resolved=$(/usr/bin/readlink -f "$candidate") || continue
      translated=$(/usr/bin/wslpath -w "$resolved" 2>/dev/null) || continue
      case "$translated" in [a-zA-Z]:\\*) continue ;; esac
      printf '%s\n' "$candidate"; exit 0
    fi
  done
  candidate=$(type -P "$name") || continue
  resolved=$(/usr/bin/readlink -f "$candidate") || continue
  translated=$(/usr/bin/wslpath -w "$resolved" 2>/dev/null) || continue
  case "$translated" in [a-zA-Z]:\\*) continue ;; esac
  printf '%s\n' "$candidate"; exit 0
done
exit 1
""").Replace("\r\n", "\n");

    internal static readonly string Launch = (Setup + "\nexec \"$@\"").Replace("\r\n", "\n");
}
