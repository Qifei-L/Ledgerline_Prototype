#include "model.h"

#include "api.h"
#include "trace.h"

#include <QBrush>
#include <QColor>
#include <QDate>
#include <QFont>
#include <QLocale>
#include <QRegularExpression>
#include <QSet>

const QVector<Column>& JournalModel::columns()
{
    static const QStringList accTypes{"总账科目", "客户", "供应商", "银行账户"};
    static const QVector<Column> cols{
        {"postingDate", "过账日期", Kind::Date, true, false, 92},
        {"documentDate", "单据日期", Kind::ReadOnly, false, true, 92},
        {"documentType", "单据类型", Kind::Choice, true, false, 80, {"收款", "退款", "发票", "贷项通知单", "空白"}},
        {"documentNo", "单据编号", Kind::Code, true, false, 92},
        {"externalDocumentNo", "外部单据编号", Kind::Code, true, true, 110},
        {"accountType", "账户类型", Kind::Choice, true, false, 80, accTypes},
        {"accountNo", "账户编号", Kind::Lookup, true, false, 92},
        {"accountName", "账户名称", Kind::ReadOnly, false, false, 180},
        {"description", "描述", Kind::Text, true, false, 210},
        {"currencyCode", "货币代码", Kind::Code, true, true, 70},
        {"credit", "贷方金额", Kind::Credit, true, false, 116},
        {"amountLcy", "金额（本位币）", Kind::Money, false, true, 116},
        {"balAccountType", "对方账户类型", Kind::Choice, true, false, 96, accTypes},
        {"balAccountNo", "对方账户编号", Kind::Lookup, true, false, 104},
        {"appliesToDocNo", "核销单据编号", Kind::Lookup, true, false, 108},
        {"appliedYesNo", "已核销", Kind::ReadOnly, false, true, 60},
        {"appliesToDocType", "核销单据类型", Kind::ReadOnly, false, true, 96},
        {"appliesToId", "核销 ID", Kind::ReadOnly, false, true, 92},
        {"whtAmount", "预扣税额", Kind::Money, false, true, 100},
        {"netAmount", "实收金额", Kind::Money, false, true, 100},
    };
    return cols;
}

int JournalModel::col(const QString& key)
{
    const auto& c = columns();
    for (int i = 0; i < c.size(); ++i)
        if (c[i].key == key) return i;
    return -1;
}

QString JournalModel::fmtMoney(double v)
{
    static const QLocale loc(QLocale::English, QLocale::UnitedStates);
    if (qAbs(v) < 0.005) v = 0;
    return loc.toString(v, 'f', 2);
}

JournalModel::JournalModel(Api* api, QObject* parent) : QAbstractTableModel(parent), m_api(api)
{
    m_defaultDate = QDate::currentDate().toString(Qt::ISODate);
}

int JournalModel::rowOf(quint64 uid) const
{
    for (int i = 0; i < m_lines.size(); ++i)
        if (m_lines[i].uid == uid) return i;
    return -1;
}

QString JournalModel::draftDefault(int row, const QString& key) const
{
    const Line* prev = nullptr;
    for (int i = row - 1; i >= 0; --i)
        if (m_lines[i].lineNo != 0) { prev = &m_lines[i]; break; }
    if (key == "postingDate") return prev ? prev->d.value("postingDate").toString() : m_defaultDate;
    if (key == "documentType") return QStringLiteral("收款");
    if (key == "accountType") return QStringLiteral("客户");
    if (key == "balAccountType") return QStringLiteral("银行账户");
    if (key == "balAccountNo") return !m_bank.isEmpty() ? m_bank : prev ? prev->d.value("balAccountNo").toString() : QString();
    return {};
}

QString JournalModel::value(int row, const QString& key) const
{
    const Line& l = m_lines[row];
    auto p = l.pending.constFind(key);
    if (p != l.pending.cend()) return *p;
    if (key == "credit") {
        if (!l.d.contains("amount")) return {};
        const double a = l.d.value("amount").toDouble();
        return qAbs(a) < 0.005 ? QString() : fmtMoney(-a);
    }
    const QJsonValue v = l.d.value(key);
    if (v.isString()) return v.toString();
    if (v.isDouble()) {
        const double x = v.toDouble();
        if ((key == "whtAmount" || key == "netAmount") && qAbs(x) < 0.005) return {};
        const int c = col(key);
        if (c >= 0 && columns()[c].kind == Kind::Money) return fmtMoney(x);
        return QString::number(x);
    }
    if (l.lineNo == 0 && !l.d.contains(key)) return draftDefault(row, key);
    return {};
}

bool JournalModel::draftEmpty(int row) const
{
    const Line& l = m_lines[row];
    if (l.lineNo != 0 || !l.pending.isEmpty() || !l.errors.isEmpty()) return false;
    for (const Op& op : m_queue)
        if (op.uid == l.uid) return false;
    return true;
}

QString JournalModel::errorAt(const QModelIndex& index) const
{
    if (!index.isValid()) return {};
    return m_lines[index.row()].errors.value(columns()[index.column()].key);
}

QVariant JournalModel::data(const QModelIndex& index, int role) const
{
    if (!index.isValid()) return {};
    const Column& c = columns()[index.column()];
    const Line& l = m_lines[index.row()];
    switch (role) {
    case Qt::DisplayRole:
        // Applied through 核销分录 (Applies-to ID): show which entries, since 核销单据编号 itself stays blank (BC).
        if (c.key == "appliesToDocNo" && !l.pending.contains(c.key) && l.d.value("appliesToDocNo").toString().isEmpty()
            && !l.d.value("appliesToId").toString().isEmpty())
            return QStringLiteral("（ID）") + l.d.value("appliedEntries").toString();
        return value(index.row(), c.key);
    case Qt::EditRole:
        if (c.kind == Kind::Credit && !l.pending.contains("credit")) {
            const double a = l.d.value("amount").toDouble();
            return qAbs(a) < 0.005 ? QString() : QString::number(-a, 'f', 2);
        }
        return value(index.row(), c.key);
    case Qt::TextAlignmentRole:
        if (c.kind == Kind::Credit || c.kind == Kind::Money) return int(Qt::AlignRight | Qt::AlignVCenter);
        return int(Qt::AlignLeft | Qt::AlignVCenter);
    case Qt::ForegroundRole:
        if (l.errors.contains(c.key)) return QBrush(QColor(0xb0, 0x00, 0x20));
        if (l.lineNo == 0 && !l.pending.contains(c.key) && !l.d.contains(c.key)) return QBrush(QColor(0x90, 0x90, 0x90));
        if (c.key == "appliesToDocNo" && l.d.value("appliesToDocNo").toString().isEmpty() && !l.d.value("appliesToId").toString().isEmpty())
            return QBrush(QColor(0x55, 0x6b, 0x8a));
        return {};
    case Qt::BackgroundRole:
        if (l.errors.contains(c.key)) return QBrush(QColor(0xff, 0xd6, 0xd6));
        if (!c.editable) return QBrush(QColor(0xf4, 0xf5, 0xf7));
        return {};
    case Qt::ToolTipRole:
        if (l.errors.contains(c.key)) return l.errors.value(c.key);
        return {};
    default:
        return {};
    }
}

QVariant JournalModel::headerData(int section, Qt::Orientation o, int role) const
{
    if (role != Qt::DisplayRole) return {};
    if (o == Qt::Horizontal) return columns()[section].title;
    return m_lines[section].lineNo == 0 ? QStringLiteral("*") : QString::number(section + 1);
}

Qt::ItemFlags JournalModel::flags(const QModelIndex& index) const
{
    if (!index.isValid()) return Qt::NoItemFlags;
    Qt::ItemFlags f = Qt::ItemIsEnabled | Qt::ItemIsSelectable;
    if (columns()[index.column()].editable) f |= Qt::ItemIsEditable;
    return f;
}

// 2026-11-22, 2026/11/22, 20261122, 11-22, 1122, 22 (day of the reference month), t / 今天.
static QDate parseDate(QString t, const QDate& ref)
{
    t = t.trimmed().toLower();
    if (t == "t" || t == QStringLiteral("今天")) return QDate::currentDate();
    t.replace('/', '-').replace('.', '-');
    static const QRegularExpression ymd("^(\\d{4})-(\\d{1,2})-(\\d{1,2})$"), md("^(\\d{1,2})-(\\d{1,2})$"), digits("^\\d+$");
    if (auto m = ymd.match(t); m.hasMatch()) return QDate(m.captured(1).toInt(), m.captured(2).toInt(), m.captured(3).toInt());
    if (auto m = md.match(t); m.hasMatch()) return QDate(ref.year(), m.captured(1).toInt(), m.captured(2).toInt());
    if (digits.match(t).hasMatch()) {
        if (t.size() == 8) return QDate(t.left(4).toInt(), t.mid(4, 2).toInt(), t.mid(6, 2).toInt());
        if (t.size() == 4) return QDate(ref.year(), t.left(2).toInt(), t.mid(2, 2).toInt());
        if (t.size() <= 2) return QDate(ref.year(), ref.month(), t.toInt());
    }
    return {};
}

bool JournalModel::setData(const QModelIndex& index, const QVariant& value, int role)
{
    if (!index.isValid() || role != Qt::EditRole) return false;
    const Column& c = columns()[index.column()];
    if (!c.editable) return false;
    const int row = index.row();
    Line& l = m_lines[row];
    const QString t = value.toString().trimmed();
    if (t == data(index, Qt::EditRole).toString() && !l.errors.contains(c.key)) return true;   // nothing changed: no write

    QJsonValue v = t;
    QString shown = t;
    auto refuse = [&](const QString& msg) {
        l.pending[c.key] = t;
        l.pendingSeq[c.key] = ++m_seq;
        l.errors[c.key] = msg;
        emit dataChanged(index, index);
        emit saveState(msg, true);
        return true;
    };
    if (c.kind == Kind::Date && !t.isEmpty()) {
        QDate ref = QDate::fromString(this->value(row, c.key), Qt::ISODate);
        if (!ref.isValid()) ref = QDate::currentDate();
        const QDate d = parseDate(t, ref);
        if (!d.isValid()) return refuse(QStringLiteral("日期看不懂：%1（例：2026-11-22、1122、22）").arg(t));
        shown = d.toString(Qt::ISODate);
        v = shown;
    } else if (c.kind == Kind::Credit) {
        if (t.isEmpty()) {
            v = 0;
        } else {
            QString s = t;
            s.remove(',').remove(' ').remove(QChar(0xFF0C));
            bool ok = false;
            const double x = s.toDouble(&ok);
            if (!ok) return refuse(QStringLiteral("金额看不懂：%1").arg(t));
            v = -x;
            shown = fmtMoney(x);
        }
    } else if (c.key == "documentType" && t == QStringLiteral("空白")) {
        v = QString();
    }

    const quint64 seq = ++m_seq;
    l.pending[c.key] = shown;
    l.pendingSeq[c.key] = seq;
    l.errors.remove(c.key);
    emit dataChanged(index, index);
    enqueue({l.uid, 0, "set", QJsonObject{{c.key == "credit" ? QStringLiteral("amount") : c.key, v}}, {c.key}, seq});
    return true;
}

void JournalModel::enqueue(Op op)
{
    m_queue.enqueue(std::move(op));
    emit saveState(QStringLiteral("保存中…"), false);
    pump();
}

void JournalModel::pump()
{
    if (m_busy) return;
    if (m_queue.isEmpty()) { flushIdle(); return; }
    const Op op = m_queue.dequeue();
    const int row = rowOf(op.uid);
    QJsonObject params{{"batch", m_batch}};
    if (!m_bank.isEmpty()) params["bank"] = m_bank;
    QJsonObject body{{"params", params}};
    bool insert = false;
    if (op.kind == "delete") {
        body["op"] = "delete";
        body["key"] = QJsonObject{{"lineNo", op.lineNo}};
    } else {
        if (row < 0) { pump(); return; }   // the line was deleted meanwhile
        const Line& l = m_lines[row];
        insert = l.lineNo == 0;
        body["op"] = insert ? "insert" : "update";
        if (!insert) body["key"] = QJsonObject{{"lineNo", l.lineNo}};
        body["values"] = op.values;
    }
    m_busy = true;
    m_api->write("cash-receipt-lines", body, this, [this, op, insert](const Api::Reply& r) {
        m_busy = false;
        Trace::sample(QStringLiteral("write round trip"), r.ms);
        const int row = rowOf(op.uid);
        if (r.ok) {
            const int newNo = r.json.value("key").toObject().value("lineNo").toInt();
            if (row >= 0 && op.kind == "set") {
                Line& l = m_lines[row];
                if (l.lineNo == 0) l.lineNo = newNo;
                for (const QString& k : op.keys)
                    if (l.pendingSeq.value(k) == op.seq) { l.pending.remove(k); l.pendingSeq.remove(k); }
            } else if (row < 0 && insert && newNo != 0) {
                m_queue.enqueue({0, newNo, "delete", {}, {}, ++m_seq});   // deleted while its insert was on the way
            }
            Trace::reply.start();
            merge(r.json.value("rows").toArray(), r.json.value("record").toObject());
            emit saveState(QStringLiteral("已保存（%1 ms）").arg(r.ms, 0, 'f', 0), false);
        } else if (op.kind == "delete") {
            emit saveState(QStringLiteral("删除失败：") + r.error, true);
            reload();
        } else if (row >= 0) {
            Line& l = m_lines[row];
            QString k = r.field == "amount" ? QStringLiteral("credit") : r.field;
            if (col(k) < 0) k = op.keys.value(0);
            l.errors[k] = r.error;
            emit dataChanged(index(row, 0), index(row, columnCount() - 1));
            emit saveState(r.error, true);
        }
        pump();
    });
}

void JournalModel::merge(const QJsonArray& rows, const QJsonObject& record)
{
    m_record = record;
    QVector<Line> incoming;
    QSet<int> nos;
    for (const auto& v : rows) {
        Line n;
        n.d = v.toObject();
        n.lineNo = n.d.value("lineNo").toInt();
        nos.insert(n.lineNo);
        incoming.append(n);
    }
    for (int i = m_lines.size() - 1; i >= 0; --i)
        if (m_lines[i].lineNo != 0 && !nos.contains(m_lines[i].lineNo)) {
            beginRemoveRows({}, i, i);
            m_lines.remove(i);
            endRemoveRows();
        }
    int i = 0;
    const int last = columnCount() - 1;
    for (auto& n : incoming) {
        int at = -1;
        for (int j = i; j < m_lines.size(); ++j)
            if (m_lines[j].lineNo == n.lineNo) { at = j; break; }
        if (at >= 0) {
            m_lines[at].d = n.d;
            emit dataChanged(index(at, 0), index(at, last));   // the delegate never overwrites an open editor
            i = at + 1;
        } else {
            n.uid = m_nextUid++;
            beginInsertRows({}, i, i);
            m_lines.insert(i, n);
            endInsertRows();
            ++i;
        }
    }
    emit headerDataChanged(Qt::Vertical, 0, qMax(0, m_lines.size() - 1));
    emit totalsChanged();
}

void JournalModel::reload(std::function<void()> done)
{
    QUrlQuery q;
    q.addQueryItem("batch", m_batch);
    m_api->get("cash-receipt-lines", q, this, [this, done](const Api::Reply& r) {
        if (!r.ok && !r.error.contains(QStringLiteral("没有日记账批"))) {
            emit saveState(r.error, true);
            return;
        }
        beginResetModel();
        m_lines.clear();
        m_queue.clear();
        m_record = r.json.value("record").toObject();
        for (const auto& v : r.json.value("rows").toArray()) {
            Line n;
            n.uid = m_nextUid++;
            n.d = v.toObject();
            n.lineNo = n.d.value("lineNo").toInt();
            m_lines.append(n);
        }
        endResetModel();
        if (m_lines.isEmpty()) appendDraft();
        emit totalsChanged();
        emit loaded();
        emit saveState(QStringLiteral("已载入 %1 行（%2 ms）").arg(r.json.value("rows").toArray().size()).arg(r.ms, 0, 'f', 0), false);
        if (done) done();
    });
}

int JournalModel::appendDraft()
{
    if (!m_lines.isEmpty() && isDraft(m_lines.size() - 1) && draftEmpty(m_lines.size() - 1)) return m_lines.size() - 1;
    Line l;
    l.uid = m_nextUid++;
    beginInsertRows({}, m_lines.size(), m_lines.size());
    m_lines.append(l);
    endInsertRows();
    return m_lines.size() - 1;
}

void JournalModel::removeEmptyDraft(quint64 uid)
{
    const int row = rowOf(uid);
    if (row < 0 || !isDraft(row) || !draftEmpty(row)) return;
    beginRemoveRows({}, row, row);
    m_lines.remove(row);
    endRemoveRows();
}

void JournalModel::deleteRow(int row)
{
    if (row < 0 || row >= m_lines.size()) return;
    const Line l = m_lines[row];
    beginRemoveRows({}, row, row);
    m_lines.remove(row);
    endRemoveRows();
    for (int i = m_queue.size() - 1; i >= 0; --i)
        if (m_queue[i].uid == l.uid && m_queue[i].kind != "delete") m_queue.removeAt(i);
    if (l.lineNo != 0) enqueue({0, l.lineNo, "delete", {}, {}, ++m_seq});
    emit headerDataChanged(Qt::Vertical, 0, qMax(0, m_lines.size() - 1));
    emit totalsChanged();
}

LookupSpec JournalModel::lookupFor(const QModelIndex& index) const
{
    LookupSpec s;
    const QString key = columns()[index.column()].key;
    const int row = index.row();
    if (key == "accountNo" || key == "balAccountNo") {
        s.source = "journal-accounts";
        s.query.addQueryItem("type", value(row, key == "accountNo" ? "accountType" : "balAccountType"));
        s.valueKey = "no";
        s.labelKey = "name";
    } else if (key == "appliesToDocNo") {
        s.source = "journal-apply-docs";
        s.query.addQueryItem("accountType", value(row, "accountType"));
        s.query.addQueryItem("accountNo", value(row, "accountNo"));
        s.valueKey = "documentNo";
        s.labelKey = "label";
        s.cacheable = false;
    }
    return s;
}

double JournalModel::totalCredit() const
{
    double t = 0;
    for (const Line& l : m_lines) t -= l.d.value("amount").toDouble();
    return t;
}

double JournalModel::documentBalance(int row, QString* docNo) const
{
    if (row < 0 || row >= m_lines.size()) return 0;
    const QString doc = m_lines[row].d.value("documentNo").toString();
    const QString date = m_lines[row].d.value("postingDate").toString();
    if (docNo) *docNo = doc;
    double b = 0;
    for (const Line& l : m_lines) {
        if (l.lineNo == 0 || l.d.value("documentNo").toString() != doc || l.d.value("postingDate").toString() != date) continue;
        if (!l.d.value("balAccountNo").toString().isEmpty()) continue;   // a line with a balancing account balances itself
        const QJsonValue lcy = l.d.value("amountLcy");
        b += lcy.isDouble() ? lcy.toDouble() : l.d.value("amount").toDouble();
    }
    return b;
}

void JournalModel::whenIdle(std::function<void()> f)
{
    if (idle()) f();
    else m_idle.append(std::move(f));
}

void JournalModel::flushIdle()
{
    auto fs = std::move(m_idle);
    m_idle.clear();
    for (auto& f : fs) f();
}
