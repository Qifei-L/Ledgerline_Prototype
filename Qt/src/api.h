#pragma once
// The C# prototype's desktop API (JSON): GET /api/ui/data/{source}, POST /api/ui/write/{name}, POST /api/ui/run/{action}.
// All calls are async; the callback runs on the UI thread, and not at all once `ctx` is gone.
#include <QJsonObject>
#include <QNetworkAccessManager>
#include <QObject>
#include <QUrlQuery>
#include <functional>

class Api : public QObject {
    Q_OBJECT
public:
    struct Reply {
        bool ok = false;
        QJsonObject json;
        QString error;   // server's message (Chinese) or a connection error
        QString field;   // the field a refused write names
        double ms = 0;   // round trip
    };
    using Cb = std::function<void(const Reply&)>;

    explicit Api(const QString& base, QObject* parent = nullptr);
    QString base() const { return m_base; }

    void get(const QString& source, const QUrlQuery& q, QObject* ctx, Cb cb);
    void write(const QString& name, const QJsonObject& body, QObject* ctx, Cb cb);
    void run(const QString& action, const QJsonObject& params, bool preview, QObject* ctx, Cb cb);

private:
    void post(const QString& path, const QJsonObject& body, QObject* ctx, Cb cb);
    void track(class QNetworkReply* r, QObject* ctx, Cb cb);

    QNetworkAccessManager m_nam;
    QString m_base;
};
