# Dev-only mock of the KGS web server: serves WebUI statics plus
# synthetic telemetry so the dashboard can be tested without KSP.
import json, math, os, time, random
from http.server import HTTPServer, SimpleHTTPRequestHandler

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "WebUI")
START = time.time()

FIELDS = [
    {"id": "kgs.alt_agl.ab12", "key": "altimeter.radar", "label": "Radar Alt", "unit": "m", "prec": 1, "source": "Radar Altimeter"},
    {"id": "kgs.stock.cafe", "key": "sensor.thermometer", "label": "Temperature", "unit": "K", "prec": 1, "source": "Thermometer"},
    {"id": "kgs.stock.d00d", "label": "Static pressure", "unit": "kPa", "prec": 2, "source": "Barometer"},
    {"id": "kgs.stockbeef", "label": "Acceleration", "unit": "g", "prec": 2, "source": "Accelerometer"},
    {"id": "kgs.stock.f17e", "label": "Local gravity", "unit": "m/s^2", "prec": 2, "source": "Gravimeter"},
]

class H(SimpleHTTPRequestHandler):
    def __init__(self, *a, **kw):
        super().__init__(*a, directory=ROOT, **kw)

    def log_message(self, *a):
        pass

    def do_GET(self):
        if self.path.startswith("/api/telemetry"):
            return self.json(telemetry())
        if self.path.startswith("/api/catalog"):
            return self.json([
                {"key": "altimeter.basic", "label": "Radar altitude", "unit": "m", "prec": 0, "source": "Basic Radar"},
                {"key": "altimeter.radar", "label": "Radar altitude", "unit": "m", "prec": 1, "source": "Radar Altimeter"},
                {"key": "altimeter.advanced", "label": "Radar altitude", "unit": "m", "prec": 2, "source": "Advanced Radar"},
                {"key": "sensor.thermometer", "label": "Temperature", "unit": "K", "prec": 1, "source": "Thermometer"},
                {"key": "sensor.barometer", "label": "Static pressure", "unit": "kPa", "prec": 2, "source": "Barometer"},
                {"key": "sensor.accelerometer", "label": "Acceleration", "unit": "g", "prec": 2, "source": "Accelerometer"},
                {"key": "sensor.gravimeter", "label": "Local gravity", "unit": "m/s^2", "prec": 2, "source": "Gravimeter"},
            ])
        if self.path.startswith("/api/fields"):
            return self.json([{k: v for k, v in f.items()} for f in FIELDS])
        if self.path.startswith("/api/rate"):
            return self.json({"hz": 5})
        if self.path.startswith("/api/vessel"):
            return self.json({"name": "Test Probe", "body": "Kerbin", "situation": "Flying"})
        return super().do_GET()

    def json(self, obj):
        data = json.dumps(obj).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

def telemetry():
    t = time.time() - START
    # simulate occasional link dropouts: linked 80% of the time
    linked = (t % 40) < 32
    fields = []
    for i, f in enumerate(FIELDS):
        val = 500 + 300 * math.sin(t / 4 + i) + random.uniform(-5, 5)
        if f["unit"] == "K":
            val = 290 + 20 * math.sin(t / 20)
        if linked:
            fields.append(dict(f, value=round(val, 2), state="active"))
        else:
            nf = dict(f)
            nf["state"] = "nolink"
            nf["value"] = None
            fields.append(nf)
    return {
        "status": "ok" if linked else "nolink",
        "rate": 0.2,
        "hz": 5.0 if linked else 0,
        "vessel": {"name": "Test Probe", "body": "Kerbin", "situation": "Flying"},
        "fields": fields,
    }

if __name__ == "__main__":
    print("mock on http://localhost:8399")
    HTTPServer(("127.0.0.1", 8399), H).serve_forever()
