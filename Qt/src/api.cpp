#include "api.h"

#include <QElapsedTimer>
#include <QJsonDocument>
#include <QNetworkProxy>
#include <QNetworkReply>
#include <QNetworkRequest>
#include <memory>

Api::Api(const QString& base, QObject* parent) : QObject(parent), m_base(base)
{
    while (m_base.endsWith('/')) m_base.chop(1);
    m_nam.setProxy(QNetworkProxy::NoProxy);   // no proxy auto-detection delay on the first request
}

static QNetworkRequest request(const QUrl& url)
{
    QNetworkRequest r(url);
    r.setRawHeader("Accept", "application/json");
    r.setHeader(QNetworkRequest::ContentTypeHeader, QByteArrayLiteral("application/json; charset=utf-8"));
    r.setAttribute(QNetworkRequest::Http2AllowedAttribute, false);
    return r;
}

void Api::get(const QString& source, const QUrlQuery& q, QObject* ctx, Cb cb)
{
    QUrl url(m_base + QStringLiteral("/api/ui/data/") + source);
    url.setQuery(q);
    track(m_nam.get(request(url)), ctx, std::move(cb));
}

void Api::write(const QString& name, const QJsonObject& body, QObject* ctx, Cb cb)
{
    post(QStringLiteral("/api/ui/write/") + name, body, ctx, std::move(cb));
}

void Api::run(const QString& action, const QJsonObject& params, bool preview, QObject* ctx, Cb cb)
{
    post(QStringLiteral("/api/ui/run/") + action, QJsonObject{{"params", params}, {"preview", preview}}, ctx, std::move(cb));
}

void Api::post(const QString& path, const QJsonObject& body, QObject* ctx, Cb cb)
{
    track(m_nam.post(request(QUrl(m_base + path)), QJsonDocument(body).toJson(QJsonDocument::Compact)), ctx, std::move(cb));
}

void Api::track(QNetworkReply* r, QObject* ctx, Cb cb)
{
    auto t = std::make_shared<QElapsedTimer>();
    t->start();
    connect(r, &QNetworkReply::finished, r, &QObject::deleteLater);
    connect(r, &QNetworkReply::finished, ctx, [r, t, cb = std::move(cb)] {
        Reply out;
        out.ms = t->nsecsElapsed() / 1e6;
        const int status = r->attribute(QNetworkRequest::HttpStatusCodeAttribute).toInt();
        const QByteArray body = r->readAll();
        const QJsonDocument doc = QJsonDocument::fromJson(body);
        out.json = doc.object();
        if (status == 0) {
            out.error = QStringLiteral("连接不上服务器：%1").arg(r->errorString());
        } else if (status >= 400) {
            out.error = out.json.value("error").toString();
            if (out.error.isEmpty()) out.error = QStringLiteral("服务器错误 HTTP %1").arg(status);
            out.field = out.json.value("field").toString();
        } else {
            out.ok = true;
        }
        cb(out);
    });
}
