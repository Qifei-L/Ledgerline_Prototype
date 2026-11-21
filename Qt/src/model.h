#pragma once
// The cash receipt journal's lines (source cash-receipt-lines, write cash-receipt-lines). Edits show at once (the user's text),
// are queued and written one at a time; each reply's rows are merged in place so the grid never resets while typing.
// A draft line (lineNo 0) lives only here until something is typed in it; then it is inserted.
#include <QAbstractTableModel>
#include <QHash>
#include <QJsonArray>
#include <QJsonObject>
#include <QQueue>
#include <QStringList>
#include <QUrlQuery>
#include <QVector>
#include <functional>

class Api;

enum class Kind { Date, Choice, Code, Lookup, Text, Credit, Money, ReadOnly };

struct Column {
    QString key;
    QString title;
    Kind kind;
    bool editable;
    bool optional;   // hidden by default; the 列… menu shows it
    int width;
    QStringList options = {};
};

struct LookupSpec {
    QString source;
    QUrlQuery query;
    QString valueKey;
    QString labelKey;
    bool cacheable = true;
};

struct Line {
    quint64 uid = 0;
    int lineNo = 0;                        // 0 = draft, not on the server yet
    QJsonObject d;                         // the server's row
    QHash<QString, QString> pending;       // column key → the user's text, until the write that carries it succeeds
    QHash<QString, quint64> pendingSeq;
    QHash<QString, QString> errors;        // column key → the server's message
};

class JournalModel : public QAbstractTableModel {
    Q_OBJECT
public:
    JournalModel(Api* api, QObject* parent = nullptr);

    static const QVector<Column>& columns();
    static int col(const QString& key);
    static QString fmtMoney(double v);

    int rowCount(const QModelIndex& = {}) const override { return m_lines.size(); }
    int columnCount(const QModelIndex& = {}) const override { return columns().size(); }
    QVariant data(const QModelIndex& index, int role) const override;
    QVariant headerData(int section, Qt::Orientation o, int role) const override;
    Qt::ItemFlags flags(const QModelIndex& index) const override;
    bool setData(const QModelIndex& index, const QVariant& value, int role) override;

    void setBatch(const QString& b) { m_batch = b; }
    QString batch() const { return m_batch; }
    void setBank(const QString& b) { m_bank = b; }
    void setDefaultDate(const QString& d) { m_defaultDate = d; }
    void reload(std::function<void()> done = {});

    const Line& line(int row) const { return m_lines[row]; }
    QString value(int row, const QString& key) const;   // what the cell holds (pending text, server value or draft default)
    bool isDraft(int row) const { return m_lines[row].lineNo == 0; }
    bool draftEmpty(int row) const;
    int appendDraft();                 // returns the row (an existing empty draft is reused)
    void removeEmptyDraft(quint64 uid);
    void deleteRow(int row);
    LookupSpec lookupFor(const QModelIndex& index) const;
    QString errorAt(const QModelIndex& index) const;

    double totalCredit() const;
    double documentBalance(int row, QString* docNo) const;
    double totalBalance() const { return m_record.value("totalBalance").toDouble(); }
    bool idle() const { return !m_busy && m_queue.isEmpty(); }
    void whenIdle(std::function<void()> f);

signals:
    void saveState(const QString& text, bool error);
    void totalsChanged();
    void loaded();

private:
    struct Op {
        quint64 uid;
        int lineNo;          // for a delete (the line is gone from m_lines already)
        QString kind;        // "set" (insert or update) | "delete"
        QJsonObject values;
        QStringList keys;    // column keys the values came from
        quint64 seq;
    };
    int rowOf(quint64 uid) const;
    QString draftDefault(int row, const QString& key) const;
    void enqueue(Op op);
    void pump();
    void merge(const QJsonArray& rows, const QJsonObject& record);
    void flushIdle();

    Api* m_api;
    QVector<Line> m_lines;
    QJsonObject m_record;
    QString m_batch = QStringLiteral("收款");
    QString m_bank;
    QString m_defaultDate;
    quint64 m_nextUid = 1;
    quint64 m_seq = 0;
    QQueue<Op> m_queue;
    bool m_busy = false;
    QVector<std::function<void()>> m_idle;
};
