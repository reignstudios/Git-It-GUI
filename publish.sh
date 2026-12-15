#!/bin/sh
set -eu
exec python3 "$(dirname "$0")/packaging/publish.py" "$@"
