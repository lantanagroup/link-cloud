#!/usr/bin/env bash
# Opt-in disk cleanup for this repository's docker compose project.
#
# The project name is this directory's name, lowercased, with every
# character outside [a-z0-9_-] removed. It must start with a letter or
# digit. That is the name compose uses when nothing overrides it. Every
# compose command passes it with -p and this repository's compose file
# with -f. The script does not ask compose which name to use: compose
# would also read COMPOSE_PROJECT_NAME from the process environment and
# from the .env file next to docker-compose.yml. Unsetting the process
# variable does not stop the .env value from being used.
#
# When the process environment or that .env file names a different
# project, the script prints each name and where it came from. An
# interactive run asks which one to clean and aborts if you press Enter.
# A non-interactive run stops unless --project-name is one of those
# names. A name that matches none of them is refused.
#
# Always, for that one project:
#   docker compose down -v --remove-orphans
#   docker image prune of dangling images labeled for the project
#
# Only with --prune-build-cache, or after an interactive yes:
#   docker builder prune --keep-storage 10GB
# The build cache is shared by every project on this Docker daemon.
#
# Does not run docker system prune, docker volume prune, or docker image prune -a.
# Does not remove named images, and does not remove the Aspire AppHost volumes
# (link-aspire-*). Those are reset with the command in DotNet/Link.AspireAppHost/README.md.
#
# Usage, from anywhere:
#   ./Scripts/docker-compose.disk-cleanup.sh
#   ./Scripts/docker-compose.disk-cleanup.sh --prune-build-cache
#   ./Scripts/docker-compose.disk-cleanup.sh --skip-build-cache
#   ./Scripts/docker-compose.disk-cleanup.sh --project-name <name>

set -euo pipefail

prune_build_cache=0
skip_build_cache=0
project_name_set=0
requested_name=""

usage() {
  sed -n '2,35p' "$0"
}

while [ $# -gt 0 ]; do
  case "$1" in
    --prune-build-cache) prune_build_cache=1 ;;
    --skip-build-cache) skip_build_cache=1 ;;
    --project-name)
      shift
      if [ $# -eq 0 ]; then
        echo '--project-name needs a project name.' >&2
        exit 2
      fi
      project_name_set=1
      requested_name="$1"
      ;;
    --project-name=*)
      project_name_set=1
      requested_name="${1#--project-name=}"
      ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown argument: $1" >&2; usage >&2; exit 2 ;;
  esac
  shift
done

if [ "$prune_build_cache" -eq 1 ] && [ "$skip_build_cache" -eq 1 ]; then
  echo 'Pass only one of --prune-build-cache and --skip-build-cache.' >&2
  exit 2
fi

script_path="${0//\\//}"
script_dir="${script_path%/*}"
if [ -z "$script_dir" ] || [ "$script_dir" = "$script_path" ]; then
  script_dir="."
fi
ROOT="$(cd "$script_dir/.." && pwd)"
COMPOSE_FILE="$ROOT/docker-compose.yml"
if [ ! -f "$COMPOSE_FILE" ]; then
  echo "docker-compose.yml was not found at $COMPOSE_FILE." >&2
  exit 1
fi
cd "$ROOT"

valid_project_name() {
  [[ "$1" =~ ^[a-z0-9][a-z0-9_-]*$ ]]
}

normalize_directory_name() {
  local base="$1"
  # macOS /bin/bash is 3.2 and rejects ${base,,}. tr is the same ASCII lowercase.
  base="$(printf '%s' "$base" | tr '[:upper:]' '[:lower:]')"
  local out="" i char
  for ((i = 0; i < ${#base}; i++)); do
    char="${base:i:1}"
    if [[ "$char" =~ [a-z0-9_-] ]]; then
      out+="$char"
    fi
  done
  printf '%s' "$out"
}

dotenv_unquote() {
  local raw="$1"
  local len=${#raw}
  if [ "$len" -ge 1 ] && [ "${raw:0:1}" = '"' ]; then
    local out="" i=1 char next
    while [ "$i" -lt "$len" ]; do
      char="${raw:i:1}"
      if [ "$char" = '\' ]; then
        next="${raw:i+1:1}"
        case "$next" in
          n) out+=$'\n' ;;
          r) out+=$'\r' ;;
          t) out+=$'\t' ;;
          '"' | \\) out+="$next" ;;
          '') ;;
          *) out+="$next" ;;
        esac
        i=$((i + 2))
        continue
      fi
      if [ "$char" = '"' ]; then
        printf '%s' "$out"
        return 0
      fi
      out+="$char"
      i=$((i + 1))
    done
    printf '%s' "$out"
    return 0
  fi
  if [ "$len" -ge 1 ] && [ "${raw:0:1}" = "'" ]; then
    local rest="${raw:1}"
    printf '%s' "${rest%%\'*}"
    return 0
  fi
  local unquoted="$raw"
  unquoted="${unquoted%"${unquoted##*[![:space:]]}"}"
  local kept="${unquoted%%[[:space:]]#*}"
  if [ "$kept" != "$unquoted" ]; then
    kept="${kept%"${kept##*[![:space:]]}"}"
  fi
  printf '%s' "$kept"
}

# Prints the value and returns 0 when the key is set. Returns 1 when it is absent.
read_dotenv() {
  local file="$1"
  local key="$2"
  local line name raw found=0 result=""
  while IFS= read -r line || [ -n "$line" ]; do
    line="${line%$'\r'}"
    line="${line#"${line%%[![:space:]]*}"}"
    [ -z "$line" ] && continue
    [[ "$line" == \#* ]] && continue
    if [[ "$line" == export[[:space:]]* ]]; then
      line="${line#export}"
      line="${line#"${line%%[![:space:]]*}"}"
    fi
    [[ "$line" == *"="* ]] || continue
    name="${line%%=*}"
    name="${name%"${name##*[![:space:]]}"}"
    raw="${line#*=}"
    raw="${raw#"${raw%%[![:space:]]*}"}"
    [ "$name" = "$key" ] || continue
    result="$(dotenv_unquote "$raw")"
    found=1
  done < "$file"
  if [ "$found" -eq 1 ]; then
    printf '%s' "$result"
    return 0
  fi
  return 1
}

origins=()
values=()
valids=()
usable=()

add_source() {
  local origin="$1"
  local value="$2"
  origins+=("$origin")
  values+=("$value")
  if valid_project_name "$value"; then
    valids+=(1)
    local existing seen=0
    if [ "${#usable[@]}" -gt 0 ]; then
      for existing in "${usable[@]}"; do
        if [ "$existing" = "$value" ]; then
          seen=1
          break
        fi
      done
    fi
    if [ "$seen" -eq 0 ]; then
      usable+=("$value")
    fi
  else
    valids+=(0)
  fi
}

show_sources() {
  local heading="$1"
  local i shown note
  echo "$heading"
  for ((i = 0; i < ${#origins[@]}; i++)); do
    shown="${values[$i]}"
    if [ -z "$shown" ]; then
      shown='(empty)'
    fi
    note=""
    if [ "${valids[$i]}" -ne 1 ]; then
      note=' (not a valid project name)'
    fi
    echo "  ${origins[$i]}: ${shown}${note}"
  done
}

join_usable() {
  local out="" name
  # set -u on bash before 4.4 errors on an empty "${usable[@]}".
  if [ "${#usable[@]}" -eq 0 ]; then
    return 0
  fi
  for name in "${usable[@]}"; do
    if [ -n "$out" ]; then
      out="$out, $name"
    else
      out="$name"
    fi
  done
  printf '%s' "$out"
}

dir_name="$(normalize_directory_name "${ROOT##*/}")"
add_source "directory $ROOT" "$dir_name"

env_name=""
if [ -n "${COMPOSE_PROJECT_NAME+x}" ]; then
  env_name="${COMPOSE_PROJECT_NAME#"${COMPOSE_PROJECT_NAME%%[![:space:]]*}"}"
  env_name="${env_name%"${env_name##*[![:space:]]}"}"
  if [ -n "$env_name" ]; then
    add_source "process environment COMPOSE_PROJECT_NAME" "$env_name"
  fi
fi

env_file="$ROOT/.env"
if [ -f "$env_file" ]; then
  dotenv_value=""
  if dotenv_value="$(read_dotenv "$env_file" COMPOSE_PROJECT_NAME)"; then
    add_source "$env_file COMPOSE_PROJECT_NAME" "$dotenv_value"
  fi
fi

disagree=0
if ! valid_project_name "$dir_name"; then
  disagree=1
fi
for ((i = 1; i < ${#origins[@]}; i++)); do
  if [ "${valids[$i]}" -ne 1 ] || [ "${values[$i]}" != "$dir_name" ]; then
    disagree=1
  fi
done

project=""
if [ "$project_name_set" -eq 1 ]; then
  if ! valid_project_name "$requested_name"; then
    show_sources 'Compose project names this cleanup found:'
    echo "--project-name '$requested_name' is not a valid compose project name." >&2
    exit 2
  fi
  matched=0
  for ((i = 0; i < ${#origins[@]}; i++)); do
    if [ "${valids[$i]}" -eq 1 ] && [ "${values[$i]}" = "$requested_name" ]; then
      matched=1
      break
    fi
  done
  if [ "$matched" -ne 1 ]; then
    show_sources 'Compose project names this cleanup found:'
    echo "--project-name '$requested_name' does not match a project name this cleanup found." >&2
    exit 2
  fi
  project="$requested_name"
elif [ "$disagree" -eq 0 ]; then
  if ! valid_project_name "$dir_name"; then
    echo 'Could not read this compose project name. Refusing to prune images without it.' >&2
    exit 1
  fi
  project="$dir_name"
else
  show_sources 'Compose project names do not agree.'
  if [ "${#usable[@]}" -eq 0 ]; then
    echo 'No valid compose project name was found. Refusing to prune images.' >&2
    exit 1
  fi
  if [ -t 0 ]; then
    echo
    echo 'Which project should be cleaned?'
    i=1
    for name in "${usable[@]}"; do
      echo "  [$i] $name"
      i=$((i + 1))
    done
    echo 'Press Enter to abort.'
    answer=""
    read -r answer || answer=""
    answer="${answer#"${answer%%[![:space:]]*}"}"
    answer="${answer%"${answer##*[![:space:]]}"}"
    if [ -z "$answer" ]; then
      echo 'Aborted. No project was cleaned.' >&2
      exit 1
    fi
    picked=""
    for name in "${usable[@]}"; do
      if [ "$name" = "$answer" ]; then
        picked="$name"
        break
      fi
    done
    if [ -z "$picked" ] && [[ "$answer" =~ ^[0-9]+$ ]]; then
      if [ "$answer" -ge 1 ] && [ "$answer" -le "${#usable[@]}" ]; then
        picked="${usable[$((answer - 1))]}"
      fi
    fi
    if [ -z "$picked" ]; then
      echo "'$answer' is not one of the project names above." >&2
      exit 2
    fi
    project="$picked"
  else
    echo "Pass --project-name set to one of: $(join_usable)"
    echo 'This cleanup stopped because the compose project names do not agree.' >&2
    exit 1
  fi
fi

if ! docker info --format '{{.ServerVersion}}' >/dev/null 2>&1; then
  echo 'Docker is not running. Start Docker, then run this script again.' >&2
  exit 1
fi

echo "Compose project: $project"
echo "Compose file: $COMPOSE_FILE"
echo
echo 'Containers:'
docker compose -f "$COMPOSE_FILE" -p "$project" ps --all
echo
echo 'Volumes labeled for this project:'
docker volume ls --filter "label=com.docker.compose.project=$project"

echo
echo "docker compose -f $COMPOSE_FILE -p $project down -v --remove-orphans"
docker compose -f "$COMPOSE_FILE" -p "$project" down -v --remove-orphans

echo
echo "docker image prune --force --filter dangling=true --filter label=com.docker.compose.project=$project"
docker image prune --force --filter dangling=true --filter "label=com.docker.compose.project=$project"

if [ "$prune_build_cache" -eq 0 ] && [ "$skip_build_cache" -eq 0 ]; then
  if [ -t 0 ]; then
    echo
    echo 'The Docker build cache is shared by every project on this daemon.'
    printf 'Prune it down to 10GB? [y/N] '
    read -r answer
    case "$answer" in
      y|Y|yes|YES) prune_build_cache=1 ;;
      *) echo 'Leaving the build cache in place.' ;;
    esac
  else
    echo 'Build cache left in place. Re-run with --prune-build-cache to prune it to 10GB.'
  fi
fi

if [ "$prune_build_cache" -eq 1 ]; then
  echo
  echo 'docker builder prune --force --keep-storage 10GB'
  docker builder prune --force --keep-storage 10GB
fi

echo
echo 'Cleanup finished. Named images and other projects were left in place.'
