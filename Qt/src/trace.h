#pragma once
// LL_TRACE=1: latency samples (key press → editor painted, commit → grid repainted, server round trip, reply → repaint)
// written to ll_trace.log next to the exe, with a summary (median / p95 / max) when the app quits.
#include <QElapsedTimer>
#include <QString>

namespace Trace {
bool on();
void log(const QString& line);
void sample(const QString& metric, double ms);
void summary();

struct Mark {
    QElapsedTimer t;
    bool armed = false;
    void start() { t.start(); armed = true; }
    double take() { armed = false; return t.nsecsElapsed() / 1e6; }
};
extern Mark key;     // key press → editor painted
extern Mark nav;     // navigation key → grid repainted
extern Mark commit;  // editor commit → grid repainted
extern Mark reply;   // write reply merged → grid repainted
}
