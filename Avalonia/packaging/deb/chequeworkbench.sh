#!/bin/sh
set -eu

if [ -z "${CHEQUEWORKBENCH_DATA_DIRECTORY:-}" ]; then
    case "${XDG_DATA_HOME:-}" in
        /*) data_home="$XDG_DATA_HOME" ;;
        *) data_home="$HOME/.local/share" ;;
    esac
    export CHEQUEWORKBENCH_DATA_DIRECTORY="${data_home%/}/ChequeWorkbench"
fi

exec /usr/lib/chequeworkbench/ChequeWorkbench-Avalonia-ubuntu-x64 "$@"
