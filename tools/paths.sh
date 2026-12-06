# Shared by the setup scripts (source it). Prints the folder of the optional packs, the same one the app uses:
#   MUNINN_TOOLS (or PHOTOSTORY_TOOLS) when set, else <data>/tools where <data> is
#   Linux $XDG_DATA_HOME/muninn (default ~/.local/share/muninn), macOS ~/Library/Application Support/Muninn,
#   Windows (Git Bash) %LOCALAPPDATA%\Muninn.
muninn_tools_dir() {
  if [ -n "${MUNINN_TOOLS:-}" ]; then
    printf '%s\n' "$MUNINN_TOOLS"
  elif [ -n "${PHOTOSTORY_TOOLS:-}" ]; then
    printf '%s\n' "$PHOTOSTORY_TOOLS"
  else
    case "$(uname -s)" in
      Darwin) printf '%s\n' "$HOME/Library/Application Support/Muninn/tools" ;;
      MINGW*|MSYS*|CYGWIN*) printf '%s\n' "${LOCALAPPDATA:-$HOME/AppData/Local}/Muninn/tools" ;;
      *) printf '%s\n' "${XDG_DATA_HOME:-$HOME/.local/share}/muninn/tools" ;;
    esac
  fi
}
