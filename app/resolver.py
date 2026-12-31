"""Read one argument array per request. Keep imports warm and isolate cookie jars."""
import contextlib
import io
import json
import sys
import yt_dlp

for line in sys.stdin:
    output, errors = io.StringIO(), io.StringIO()
    code = 0
    with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
        try:
            yt_dlp.main(json.loads(line))
        except SystemExit as result:
            code = result.code or 0
        except Exception:
            code = 1
    print(json.dumps([code, output.getvalue(), errors.getvalue()]), flush=True)
