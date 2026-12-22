#!/usr/bin/env python3
"""
Permanent Headless Chromium CDP batch screenshot & DOM telemetry runner for Ledgerline AI Visual QA.
Usage:
  python3 tests/Ledgerline.Tests/VisualQa/capture_visual_qa.py --base-url http://127.0.0.2:5188 --cdp-port 9315 --out-dir tests/Ledgerline.Tests/VisualQa/latest --manifest <manifest.json>
"""
import argparse, asyncio, base64, json, os, shutil, subprocess, sys, time, urllib.request
import websockets


async def cdp_send(ws, msg_id, method, params=None):
    payload = {"id": msg_id, "method": method}
    if params:
        payload["params"] = params
    await ws.send(json.dumps(payload))
    while True:
        raw = await ws.recv()
        data = json.loads(raw)
        if data.get("id") == msg_id:
            return data


async def run_batch(base_url: str, cdp_port: int, out_dir: str, shots: list[dict]):
    os.makedirs(out_dir, exist_ok=True)
    user_data_dir = f"/tmp/ll_cdp_visual_qa_{cdp_port}"
    shutil.rmtree(user_data_dir, ignore_errors=True)

    chrome_bin = shutil.which("chromium") or shutil.which("google-chrome") or "/usr/bin/chromium"
    chrome_cmd = [
        chrome_bin,
        "--headless=new",
        "--no-sandbox",
        "--disable-gpu",
        "--disable-dev-shm-usage",
        f"--remote-debugging-port={cdp_port}",
        f"--user-data-dir={user_data_dir}",
        "--window-size=1440,920",
        "about:blank",
    ]
    proc = subprocess.Popen(chrome_cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    ws_url = None
    try:
        for _ in range(50):
            try:
                with urllib.request.urlopen(f"http://127.0.0.1:{cdp_port}/json", timeout=1) as resp:
                    targets = json.loads(resp.read().decode())
                    for t in targets:
                        if t.get("type") == "page" and t.get("webSocketDebuggerUrl"):
                            ws_url = t["webSocketDebuggerUrl"]
                            break
                    if ws_url:
                        break
            except Exception:
                time.sleep(0.2)
        if not ws_url:
            raise RuntimeError(f"Chromium CDP not ready on port {cdp_port}")

        results = []
        mid = 0

        async with websockets.connect(ws_url, max_size=50 * 1024 * 1024) as ws:
            async def call(method, params=None):
                nonlocal mid
                mid += 1
                return await cdp_send(ws, mid, method, params)

            await call("Page.enable")
            await call("Runtime.enable")
            await call("Emulation.setDeviceMetricsOverride", {
                "width": 1440, "height": 920, "deviceScaleFactor": 1, "mobile": False
            })

            logged_in = False

            async def ensure_login():
                nonlocal logged_in
                if logged_in:
                    return
                await call("Page.navigate", {"url": f"{base_url}/login"})
                await asyncio.sleep(1.5)
                login_js = """
                (async () => {
                  const fd = new URLSearchParams();
                  fd.append('email', 'admin@ledgerline.local');
                  fd.append('password', 'admin123');
                  const r = await fetch('/ui/login', { method: 'POST', body: fd, credentials: 'include' });
                  return r.status + ':' + r.url;
                })()
                """
                await call("Runtime.evaluate", {"expression": login_js, "awaitPromise": True, "returnByValue": True})
                logged_in = True
                await asyncio.sleep(0.5)

            for shot in shots:
                name = shot["name"]
                route = shot["route"]
                skip_auth = shot.get("skip_auth", False)
                wait_ms = shot.get("wait_ms", 2000)
                vp_w = shot.get("width", 1440)
                vp_h = shot.get("height", 920)
                full_page = shot.get("full_page", False)

                await call("Emulation.setDeviceMetricsOverride", {
                    "width": vp_w, "height": vp_h, "deviceScaleFactor": 1, "mobile": vp_w < 600
                })

                if not skip_auth:
                    await ensure_login()

                if not shot.get("stay_on_page", False):
                    await call("Page.navigate", {"url": f"{base_url}{route}"})
                    await asyncio.sleep(wait_ms / 1000.0)

                if shot.get("click_js"):
                    await call("Runtime.evaluate", {"expression": shot["click_js"], "awaitPromise": True, "returnByValue": True})
                    await asyncio.sleep(shot.get("post_click_wait_ms", 1200) / 1000.0)

                telemetry_js = """
                (() => {
                  const errUi = document.getElementById('blazor-error-ui');
                  const errVisible = !!(errUi && getComputedStyle(errUi).display !== 'none');
                  const bodyText = (document.body.innerText || '').trim();
                  const hOverflow = Math.max(0, document.documentElement.scrollWidth - window.innerWidth);
                  const brokenImgs = Array.from(document.images).filter(i => !i.complete || i.naturalWidth === 0).length;
                  return {
                    url: location.href,
                    title: document.title,
                    textLen: bodyText.length,
                    blazorError: errVisible,
                    horizontalOverflowPx: hOverflow,
                    brokenImgs: brokenImgs,
                    hasNotFound: location.href.startsWith('chrome-error://') || bodyText.includes('HTTP ERROR 404') || bodyText.includes('Sorry, there'),
                    snippet: bodyText.slice(0, 200).replace(/\\s+/g, ' ')
                  };
                })()
                """
                t_res = await call("Runtime.evaluate", {"expression": telemetry_js, "returnByValue": True})
                telemetry = t_res.get("result", {}).get("result", {}).get("value", {})

                ss_params = {"format": "png", "fromSurface": True}
                if full_page:
                    ss_params["captureBeyondViewport"] = True
                ss_res = await call("Page.captureScreenshot", ss_params)
                b64 = ss_res.get("result", {}).get("data", "")
                png_path = os.path.join(out_dir, f"{name}.png")
                with open(png_path, "wb") as f:
                    f.write(base64.b64decode(b64))

                rec = {
                    "name": name,
                    "route": route,
                    "png": png_path,
                    "pngBytes": os.path.getsize(png_path),
                    "telemetry": telemetry,
                }
                results.append(rec)
                print(f"[VISUAL-QA] {name} ({route}) -> len={telemetry.get('textLen')} overflow={telemetry.get('horizontalOverflowPx')}px blazorErr={telemetry.get('blazorError')} 404={telemetry.get('hasNotFound')}")

        out_json = os.path.join(out_dir, "manifest_results.json")
        with open(out_json, "w", encoding="utf-8") as f:
            json.dump(results, f, indent=2, ensure_ascii=False)
        print(f"DONE: {len(results)} screenshots saved to {out_dir}")
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=3)
        except Exception:
            proc.kill()
        shutil.rmtree(user_data_dir, ignore_errors=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--base-url", default="http://127.0.0.2:5188")
    ap.add_argument("--cdp-port", type=int, required=True)
    ap.add_argument("--out-dir", required=True)
    ap.add_argument("--manifest", required=True)
    args = ap.parse_args()
    with open(args.manifest, "r", encoding="utf-8") as f:
        shots = json.load(f)
    asyncio.run(run_batch(args.base_url, args.cdp_port, args.out_dir, shots))


if __name__ == "__main__":
    main()
