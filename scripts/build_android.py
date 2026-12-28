"""Builds the test version of the Android app: resolveit-client/android/ResolveIT-test.apk

    python scripts/build_android.py

Needs Node.js and Android Studio with Android SDK 34. See docs/MOBILE.md.
"""

import os
import shutil
import subprocess
import sys
from pathlib import Path

CLIENT = Path(__file__).resolve().parent.parent / "resolveit-client"
LOCAL = Path(os.environ["LOCALAPPDATA"])
SDK = Path(os.environ.get("ANDROID_HOME") or LOCAL / "Android" / "Sdk")
JAVA = Path(os.environ["ProgramFiles"]) / "Android" / "Android Studio" / "jbr"
OUTPUT = LOCAL / "ResolveIT" / "android-build"


def main() -> int:
    for folder in (SDK, JAVA):
        if not folder.exists():
            sys.exit(f"{folder} is missing. Install Android Studio.")
    env = os.environ | {"ANDROID_HOME": str(SDK), "JAVA_HOME": str(JAVA), "RESOLVEIT_ANDROID_BUILD": str(OUTPUT)}
    subprocess.run(["npm.cmd", "run", "build:app"], cwd=CLIENT, env=env, check=True)
    subprocess.run([str(CLIENT / "android" / "gradlew.bat"), "assembleDebug", "--no-daemon", "--console=plain", "-q"],
                   cwd=CLIENT / "android", env=env, check=True)
    apk = CLIENT / "android" / "ResolveIT-test.apk"
    shutil.copy(OUTPUT / "_app" / "outputs" / "apk" / "debug" / "app-debug.apk", apk)
    print(f"Ready: {apk} ({apk.stat().st_size / 1e6:.1f} MB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
