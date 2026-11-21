#pragma once
// The cash receipt journal as a local sheet: typing, paste, clear, delete rows and undo change only this model (validated against
// the cached lookup lists; names, amounts and document numbers filled locally). 保存 sends the whole batch in one call
// (run cash-receipt-replace-lines); the server re-checks and refusals come back per line and field.
#include <QAbstractTableModel>
#include <QHash>
#include <QJsonArray>
#include <QJsonObject>
#include <QStringList>
#include <QUrlQuery>
#include <QVector>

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

struct CellEdit {
    int row;
    int col;
    QString text;
};

struct OpenDoc {
    int entryNo;
    QString documentType, documentNo, postingDate, dueDate, currency;
    double remaining;   // absolute
};

struct Applied {
    int entryNo;
    QString documentNo;
    double amount;      // 0 = the whole remaining amount
};

struct Line {
    QHash<QString, QString> v;          // column key → text (credit formatted)
    QHash<QString, QString> errors;     // column key → message
    QJsonObject server;                 // the row as last loaded (read-only extras: amountLcy, whtAmount, ...)
    QVector<Applied> entries;           // 核销分录 (Applies-to ID)
    bool blank() const { return v.isEmpty() && entries.isEmpty(); }
};

class JournalModel : public QAbstractTableModel {
    Q_OBJECT
public:
    explicit JournalModel(QObject* parent = nullptr);

    static const QVector<Column>& columns();
    static int col(const QString& key);
    static QString fmtMoney(double v);
    static double parseMoney(QString s, bool* ok);

    int rowCount(const QModelIndex& = {}) const override { return m_lines.size(); }
    int columnCount(const QModelIndex& = {}) const override { return columns().size(); }
    QVariant data(const QModelIndex& index, int role) const override;
    QVariant headerData(int section, Qt::Orientation o, int role) const override;
    Qt::ItemFlags flags(const QModelIndex& index) const override;
    bool setData(const QModelIndex& index, const QVariant& value, int role) override;

    void setBatch(const QString& b) { m_batch = b; }
    QString batch() const { return m_batch; }
    void setBank(const QString& b) { m_bank = b; }
    void setAccounts(const QString& type, const QVector<QPair<QString, QString>>& items);
    void setOpenDocs(const QString& customerNo, const QVector<OpenDoc>& docs);
    const QVector<OpenDoc>* openDocs(const QString& customerNo) const;

    void load(const QJsonArray& rows, const QJsonObject& record);
    QJsonArray payload() const;
    void markSaveError(const QString& field, const QString& message);

    const Line& line(int row) const { return m_lines[row]; }
    QString value(int row, const QString& key) const { return m_lines[row].v.value(key); }
    bool isBlank(int row) const { return m_lines[row].blank(); }
    void setCells(const QVector<CellEdit>& edits);
    void deleteRows(QVector<int> rows);
    void setApplied(int row, const QString& appliesToDocNo, const QVector<Applied>& entries, double total);
    bool undo();
    LookupSpec lookupFor(const QModelIndex& index) const;
    QString errorAt(const QModelIndex& index) const;

    int dirty() const { return m_dirty; }
    int savedLines() const;
    double totalCredit() const;
    double documentBalance(int row, QString* docNo) const;
    double batchBalance() const;

signals:
    void dirtyChanged(int changes);
    void totalsChanged();
    void needOpenDocs(const QString& customerNo);

private:
    void snapshot();
    void changed(int n);
    void initBlank(int row);
    void setField(int row, const QString& key, const QString& text);
    void checkAppliesTo(int row);
    QString nextDocNo() const;
    bool unbalanced(int row) const;
    void ensureTrailingBlank();
    QString defaultFor(int row, const QString& key) const;

    QVector<Line> m_lines;
    QVector<QVector<Line>> m_undo;
    QHash<QString, QVector<QPair<QString, QString>>> m_accounts;   // account type → (no, name)
    QHash<QString, QVector<OpenDoc>> m_openDocs;                  // customer no → open entries
    QString m_batch = QStringLiteral("收款");
    QString m_bank;
    QString m_nextNo = QStringLiteral("CR00001");
    int m_dirty = 0;
};
