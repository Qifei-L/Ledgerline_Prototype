#include "trace.h"

#include <QCoreApplication>
#include <QDateTime>
#include <QDir>
#include <QFile>
#include <QMap>
#include <QTextStream>
#include <QVector>
#include <algorithm>

namespace Trace {
Mark key, nav, commit, reply;

static QMap<QString, QVector<double>>& samples()
{
    static QMap<QString, QVector<double>> s;
    return s;
}

bool on()
{
    static const bool v = qEnvironmentVariable("LL_TRACE") == QLatin1String("1");
    return v;
}

void log(const QString& line)
{
    if (!on()) return;
    static QFile f(QDir(QCoreApplication::applicationDirPath()).filePath(QStringLiteral("ll_trace.log")));
    if (!f.isOpen() && !f.open(QIODevice::Append | QIODevice::Text)) return;
    QTextStream(&f) << QDateTime::currentDateTime().toString(QStringLiteral("HH:mm:ss.zzz")) << ' ' << line << '\n';
    f.flush();
}

void sample(const QString& metric, double ms)
{
    if (!on()) return;
    samples()[metric].append(ms);
    log(QStringLiteral("%1 %2 ms").arg(metric).arg(ms, 0, 'f', 2));
}

void summary()
{
    if (!on()) return;
    for (auto it = samples().begin(); it != samples().end(); ++it) {
        auto v = it.value();
        if (v.isEmpty()) continue;
        std::sort(v.begin(), v.end());
        auto at = [&](double q) { return v[std::min<int>(v.size() - 1, int(q * (v.size() - 1) + 0.5))]; };
        log(QStringLiteral("SUMMARY %1: n=%2 median=%3 p95=%4 max=%5 ms")
                .arg(it.key()).arg(v.size()).arg(at(0.5), 0, 'f', 2).arg(at(0.95), 0, 'f', 2).arg(v.last(), 0, 'f', 2));
    }
}
}
