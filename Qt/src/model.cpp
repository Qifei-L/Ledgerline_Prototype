#include "model.h"

#include "trace.h"

#include <QBrush>
#include <QColor>
#include <QDate>
#include <QLocale>
#include <QRegularExpression>
#include <algorithm>

static const QStringList kAccTypes{"总账科目", "客户", "供应商", "银行账户"};

const QVector<Column>& JournalModel::columns()
{
    static const QVector<Column> cols{
        {"postingDate", "过账日期", Kind::Date, true, false, 92},
        {"documentType", "单据类型", Kind::Choice, true, false, 80, {"收付款", "退款", "发票", "贷项通知单", "空白"}},
        {"documentNo", "单据编号", Kind::Code, true, false, 92},
        {"externalDocumentNo", "外部单据编号", Kind::Code, true, true, 110},
        {"accountType", "账户类型", Kind::Choice, true, false, 80, kAccTypes},
        {"accountNo", "账户编号", Kind::Lookup, true, false, 92},
        {"accountName", "账户名称", Kind::ReadOnly, false, false, 180},
        {"description", "描述", Kind::Text, true, false, 210},
        {"currencyCode", "货币代码", Kind::Code, true, true, 70},
        {"credit", "贷方金额", Kind::Credit, true, false, 116},
        {"amountLcy", "金额（本位币）", Kind::Money, false, true, 116},
        {"balAccountType", "对方账户类型", Kind::Choice, true, false, 96, kAccTypes},
        {"balAccountNo", "对方账户编号", Kind::Lookup, true, false, 104},
        {"appliesToDocNo", "核销单据编号", Kind::Lookup, true, false, 130},
        {"appliedYesNo", "已核销", Kind::ReadOnly, false, true, 60},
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

double JournalModel::parseMoney(QString s, bool* ok)
{
    s = s.trimmed();
    bool negative = false;
    if (s.startsWith('(') && s.endsWith(')')) { negative = true; s = s.mid(1, s.size() - 2); }
    s.remove(',').remove(' ').remove(QChar(0xFF0C)).remove(QChar(0xA5)).remove(QChar(0xFFE5)).remove('$');
    const double x = s.toDouble(ok);
    return negative ? -x : x;
}

JournalModel::JournalModel(QObject* parent) : QAbstractTableModel(parent)
{
    ensureTrailingBlank();
}

// ---------------------------------------------------------------- reading

QVariant JournalModel::data(const QModelIndex& index, int role) const
{
    if (!index.isValid()) return {};
    const Column& c = columns()[index.column()];
    const Line& l = m_lines[index.row()];
    switch (role) {
    case Qt::DisplayRole: {
        if (c.key == "appliesToDocNo" && !l.entries.isEmpty()) {
            QStringList docs;
            for (const Applied& a : l.entries) docs << a.documentNo;
            return QStringLiteral("（ID）") + docs.join(QStringLiteral("、"));
        }
        if (c.kind == Kind::Money || (c.kind == Kind::ReadOnly && !l.v.contains(c.key))) {
            const QJsonValue v = l.server.value(c.key);
            if (v.isDouble()) return qAbs(v.toDouble()) < 0.005 && c.key != "amountLcy" ? QString() : fmtMoney(v.toDouble());
            return v.toString();
        }
        if (l.blank() && c.key == "postingDate") return {};
        return l.v.value(c.key);
    }
    case Qt::EditRole:
        if (c.kind == Kind::Credit) {
            bool ok = false;
            const double x = parseMoney(l.v.value("credit"), &ok);
            return ok && l.v.contains("credit") && !l.v.value("credit").isEmpty() ? QString::number(x, 'f', 2) : l.v.value("credit");
        }
        return l.v.value(c.key);
    case Qt::TextAlignmentRole:
        if (c.kind == Kind::Credit || c.kind == Kind::Money) return int(Qt::AlignRight | Qt::AlignVCenter);
        return int(Qt::AlignLeft | Qt::AlignVCenter);
    case Qt::ForegroundRole:
        if (l.errors.contains(c.key)) return QBrush(QColor(0xb0, 0x00, 0x20));
        if (c.key == "appliesToDocNo" && !l.entries.isEmpty()) return QBrush(QColor(0x55, 0x6b, 0x8a));
        return {};
    case Qt::BackgroundRole:
        if (l.errors.contains(c.key)) return QBrush(QColor(0xff, 0xd6, 0xd6));
        if (!c.editable) return QBrush(QColor(0xf4, 0xf5, 0xf7));
        return {};
    case Qt::ToolTipRole:
        return l.errors.value(c.key);
    default:
        return {};
    }
}

QVariant JournalModel::headerData(int section, Qt::Orientation o, int role) const
{
    if (role != Qt::DisplayRole) return {};
    if (o == Qt::Horizontal) return columns()[section].title;
    return m_lines[section].blank() ? QStringLiteral("*") : QString::number(section + 1);
}

Qt::ItemFlags JournalModel::flags(const QModelIndex& index) const
{
    if (!index.isValid()) return Qt::NoItemFlags;
    Qt::ItemFlags f = Qt::ItemIsEnabled | Qt::ItemIsSelectable;
    if (columns()[index.column()].editable) f |= Qt::ItemIsEditable;
    return f;
}

QString JournalModel::errorAt(const QModelIndex& index) const
{
    return index.isValid() ? m_lines[index.row()].errors.value(columns()[index.column()].key) : QString();
}

int JournalModel::savedLines() const
{
    int n = 0;
    for (const Line& l : m_lines) n += l.blank() ? 0 : 1;
    return n;
}

static double creditOf(const Line& l)
{
    bool ok = false;
    const double x = JournalModel::parseMoney(l.v.value("credit"), &ok);
    return ok ? x : 0;
}

double JournalModel::totalCredit() const
{
    double t = 0;
    for (const Line& l : m_lines) t += creditOf(l);
    return t;
}

double JournalModel::batchBalance() const
{
    double t = 0;
    for (const Line& l : m_lines)
        if (!l.blank() && l.v.value("balAccountNo").isEmpty()) t -= creditOf(l);
    return t;
}

double JournalModel::documentBalance(int row, QString* docNo) const
{
    if (row < 0 || row >= m_lines.size()) return 0;
    const QString doc = m_lines[row].v.value("documentNo"), date = m_lines[row].v.value("postingDate");
    if (docNo) *docNo = doc;
    double b = 0;
    for (const Line& l : m_lines)
        if (!l.blank() && l.v.value("documentNo") == doc && l.v.value("postingDate") == date && l.v.value("balAccountNo").isEmpty()) b -= creditOf(l);
    return b;
}

LookupSpec JournalModel::lookupFor(const QModelIndex& index) const
{
    LookupSpec s;
    const QString key = columns()[index.column()].key;
    const int row = index.row();
    const auto typeOf = [&](const QString& k, const QString& dflt) { const QString t = value(row, k); return t.isEmpty() ? dflt : t; };
    if (key == "accountNo" || key == "balAccountNo") {
        s.source = "journal-accounts";
        s.query.addQueryItem("type", key == "accountNo" ? typeOf("accountType", "客户") : typeOf("balAccountType", "银行账户"));
        s.valueKey = "no";
        s.labelKey = "name";
    } else if (key == "appliesToDocNo") {
        s.source = "journal-apply-docs";
        s.query.addQueryItem("accountType", typeOf("accountType", "客户"));
        s.query.addQueryItem("accountNo", value(row, "accountNo"));
        s.valueKey = "documentNo";
        s.labelKey = "label";
        s.cacheable = false;
    }
    return s;
}

// ---------------------------------------------------------------- load / save

void JournalModel::load(const QJsonArray& rows, const QJsonObject& record)
{
    beginResetModel();
    m_lines.clear();
    m_undo.clear();
    for (const auto& rv : rows) {
        const QJsonObject r = rv.toObject();
        Line l;
        l.server = r;
        for (const char* k : {"postingDate", "documentType", "documentNo", "externalDocumentNo", "accountType", "accountNo", "accountName",
                              "description", "currencyCode", "balAccountType", "balAccountNo", "appliesToDocNo"})
            l.v[k] = r.value(k).toString();
        const double amount = r.value("amount").toDouble();
        l.v["credit"] = qAbs(amount) < 0.005 ? QString() : fmtMoney(-amount);
        for (const auto& ev : r.value("appliesToEntryList").toArray()) {
            const QJsonObject e = ev.toObject();
            l.entries.append({e.value("entryNo").toInt(), e.value("documentNo").toString(), e.value("amountToApply").toDouble()});
        }
        m_lines.append(l);
    }
    if (record.contains("nextDocumentNo")) m_nextNo = record.value("nextDocumentNo").toString();
    m_lines.append(Line());
    endResetModel();
    m_dirty = 0;
    emit dirtyChanged(0);
    emit totalsChanged();
}

QJsonArray JournalModel::payload() const
{
    QJsonArray out;
    for (const Line& l : m_lines) {
        if (l.blank()) continue;
        QJsonObject o;
        for (const char* k : {"postingDate", "documentType", "documentNo", "externalDocumentNo", "accountType", "accountNo", "description",
                              "balAccountType", "balAccountNo", "appliesToDocNo"}) {
            const QString t = l.v.value(k);
            if (!t.isEmpty() || QLatin1String(k) == "description") o[k] = t == QStringLiteral("空白") ? QString() : t;
        }
        if (!l.v.value("currencyCode").isEmpty()) o["currencyCode"] = l.v.value("currencyCode");
        o["amount"] = -creditOf(l);
        if (!l.entries.isEmpty()) {
            QJsonArray es;
            for (const Applied& a : l.entries) es.append(QJsonObject{{"entryNo", a.entryNo}, {"amountToApply", a.amount}});
            o["appliesToEntries"] = es;
        }
        out.append(o);
    }
    return out;
}

void JournalModel::markSaveError(const QString& field, const QString& message)
{
    // field "line:{index}:{key}", index among the lines sent (blank lines are not sent)
    const QStringList parts = field.split(':');
    if (parts.size() < 2 || parts[0] != "line") return;
    const int idx = parts[1].toInt();
    QString key = parts.value(2) == "amount" ? QStringLiteral("credit") : parts.value(2);
    if (col(key) < 0) key = "accountNo";
    int n = -1;
    for (int r = 0; r < m_lines.size(); ++r) {
        if (m_lines[r].blank()) continue;
        if (++n == idx) {
            m_lines[r].errors[key] = message;
            emit dataChanged(index(r, 0), index(r, columnCount() - 1));
            return;
        }
    }
}

// ---------------------------------------------------------------- local edits

void JournalModel::setAccounts(const QString& type, const QVector<QPair<QString, QString>>& items)
{
    m_accounts[type] = items;
}

void JournalModel::setOpenDocs(const QString& customerNo, const QVector<OpenDoc>& docs)
{
    m_openDocs[customerNo] = docs;
    for (int r = 0; r < m_lines.size(); ++r)
        if (m_lines[r].v.value("accountNo") == customerNo && !m_lines[r].v.value("appliesToDocNo").isEmpty()) {
            checkAppliesTo(r);
            emit dataChanged(index(r, 0), index(r, columnCount() - 1));
        }
    emit totalsChanged();
}

const QVector<OpenDoc>* JournalModel::openDocs(const QString& customerNo) const
{
    auto it = m_openDocs.constFind(customerNo);
    return it == m_openDocs.cend() ? nullptr : &*it;
}

void JournalModel::snapshot()
{
    m_undo.append(m_lines);
    if (m_undo.size() > 200) m_undo.removeFirst();
}

void JournalModel::changed(int n)
{
    m_dirty += n;
    emit dirtyChanged(m_dirty);
    emit totalsChanged();
}

bool JournalModel::undo()
{
    if (m_undo.isEmpty()) return false;
    const int oldRows = m_lines.size();
    QVector<Line> prev = m_undo.takeLast();
    if (prev.size() == oldRows) {
        m_lines = prev;   // same shape: repaint in place, keeping the selection
        emit dataChanged(index(0, 0), index(m_lines.size() - 1, columnCount() - 1));
        emit headerDataChanged(Qt::Vertical, 0, m_lines.size() - 1);
    } else {
        beginResetModel();
        m_lines = prev;
        endResetModel();
    }
    changed(1);
    return true;
}

static QDate parseDate(QString t, const QDate& ref)
{
    t = t.trimmed().toLower();
    if (t == "t" || t == QStringLiteral("今天")) return QDate::currentDate();
    t.replace(QStringLiteral("年"), "-").replace(QStringLiteral("月"), "-").remove(QStringLiteral("日"));
    t.replace('/', '-').replace('.', '-');
    static const QRegularExpression ymd("^(\\d{4})-(\\d{1,2})-(\\d{1,2})$"), mdy("^(\\d{1,2})-(\\d{1,2})-(\\d{4})$"),
        md("^(\\d{1,2})-(\\d{1,2})$"), digits("^\\d+$");
    if (auto m = ymd.match(t); m.hasMatch()) return QDate(m.captured(1).toInt(), m.captured(2).toInt(), m.captured(3).toInt());
    if (auto m = mdy.match(t); m.hasMatch()) return QDate(m.captured(3).toInt(), m.captured(1).toInt(), m.captured(2).toInt());
    if (auto m = md.match(t); m.hasMatch()) return QDate(ref.year(), m.captured(1).toInt(), m.captured(2).toInt());
    if (digits.match(t).hasMatch()) {
        if (t.size() == 8) return QDate(t.left(4).toInt(), t.mid(4, 2).toInt(), t.mid(6, 2).toInt());
        if (t.size() == 4) return QDate(ref.year(), t.left(2).toInt(), t.mid(2, 2).toInt());
        if (t.size() <= 2) return QDate(ref.year(), ref.month(), t.toInt());
    }
    return {};
}

static QString incNo(const QString& no)
{
    static const QRegularExpression tail("(\\d+)$");
    const auto m = tail.match(no);
    if (!m.hasMatch()) return no + "1";
    const QString digits = m.captured(1);
    return no.left(m.capturedStart(1)) + QStringLiteral("%1").arg(digits.toLongLong() + 1, digits.size(), 10, QChar('0'));
}

QString JournalModel::nextDocNo() const
{
    // The server's next number, or past the highest one already used on the sheet.
    QString next = m_nextNo;
    static const QRegularExpression tail("(\\d+)$");
    auto num = [&](const QString& s) { const auto m = tail.match(s); return m.hasMatch() ? m.captured(1).toLongLong() : -1; };
    for (const Line& l : m_lines) {
        const QString d = l.v.value("documentNo");
        if (d.size() == next.size() && d.left(2) == next.left(2) && num(d) >= num(next)) next = incNo(d);
    }
    return next;
}

bool JournalModel::unbalanced(int row) const
{
    return qAbs(documentBalance(row, nullptr)) >= 0.005;
}

QString JournalModel::defaultFor(int row, const QString& key) const
{
    const Line* prev = nullptr;
    for (int i = row - 1; i >= 0; --i)
        if (!m_lines[i].blank()) { prev = &m_lines[i]; break; }
    if (key == "postingDate") return prev ? prev->v.value("postingDate") : QDate::currentDate().toString(Qt::ISODate);
    if (key == "documentType") return QStringLiteral("收付款");
    if (key == "accountType") return QStringLiteral("客户");
    if (key == "balAccountType") return prev && !m_bank.isEmpty() ? QStringLiteral("银行账户") : prev ? prev->v.value("balAccountType") : QStringLiteral("银行账户");
    if (key == "balAccountNo") return !m_bank.isEmpty() ? m_bank : prev ? prev->v.value("balAccountNo") : QString();
    return {};
}

void JournalModel::initBlank(int row)
{
    // BC's new line: date and balancing account from the line before, the template's types; the number by the BC rule.
    Line& l = m_lines[row];
    for (const char* k : {"postingDate", "documentType", "accountType", "balAccountType", "balAccountNo"}) l.v[k] = defaultFor(row, k);
    int prev = -1;
    for (int i = row - 1; i >= 0; --i)
        if (!m_lines[i].blank()) { prev = i; break; }
    l.v["documentNo"] = prev >= 0 && unbalanced(prev) ? m_lines[prev].v.value("documentNo") : nextDocNo();
}

static QString typeWord(const QString& type)
{
    return type == QStringLiteral("客户") ? QStringLiteral("客户") : type == QStringLiteral("供应商") ? QStringLiteral("供应商")
         : type == QStringLiteral("银行账户") ? QStringLiteral("银行账户") : QStringLiteral("总账科目");
}

void JournalModel::checkAppliesTo(int row)
{
    Line& l = m_lines[row];
    l.errors.remove("appliesToDocNo");
    const QString doc = l.v.value("appliesToDocNo");
    if (doc.isEmpty()) return;
    if (l.v.value("accountType") != QStringLiteral("客户") && l.v.value("accountType") != QStringLiteral("供应商")) {
        l.errors["appliesToDocNo"] = QStringLiteral("只有客户、供应商行能核销到单据");
        return;
    }
    const auto* docs = openDocs(l.v.value("accountNo"));
    if (!docs) { emit needOpenDocs(l.v.value("accountNo")); return; }
    for (const OpenDoc& d : *docs)
        if (d.documentNo.compare(doc, Qt::CaseInsensitive) == 0) {
            l.v["appliesToDocNo"] = d.documentNo;
            // BC: an empty amount takes the document's remaining amount.
            if (l.v.value("credit").isEmpty()) l.v["credit"] = fmtMoney(d.remaining);
            return;
        }
    l.errors["appliesToDocNo"] = QStringLiteral("%1 没有未结清的单据 %2").arg(l.v.value("accountName"), doc);
}

void JournalModel::setField(int row, const QString& key, const QString& text)
{
    Line& l = m_lines[row];
    const QString t = text.trimmed();
    l.errors.remove(key);
    if (key == "postingDate") {
        QDate ref = QDate::fromString(l.v.value(key), Qt::ISODate);
        if (!ref.isValid()) ref = QDate::currentDate();
        const QDate d = parseDate(t, ref);
        l.v[key] = d.isValid() ? d.toString(Qt::ISODate) : t;
        if (!d.isValid()) l.errors[key] = t.isEmpty() ? QStringLiteral("过账日期不能为空") : QStringLiteral("日期看不懂：%1（例：2026-11-22、2026/11/22、1122、22）").arg(t);
    } else if (key == "credit") {
        bool ok = true;
        const double x = t.isEmpty() ? 0 : parseMoney(t, &ok);
        l.v[key] = t.isEmpty() ? QString() : ok ? fmtMoney(x) : t;
        if (!ok) l.errors[key] = QStringLiteral("金额看不懂：%1").arg(t);
    } else if (key == "documentType" || key == "accountType" || key == "balAccountType") {
        const QStringList& opts = columns()[col(key)].options;
        QString v = t;
        for (const QString& o : opts)
            if (o.compare(t, Qt::CaseInsensitive) == 0) v = o;
        if (key == "documentType" && t.isEmpty()) v = QStringLiteral("空白");
        if (key != "documentType" && v != l.v.value(key)) {   // another type: the account no. no longer fits
            const QString no = key == "accountType" ? "accountNo" : "balAccountNo";
            l.v[no].clear();
            if (key == "accountType") { l.v["accountName"].clear(); l.v["appliesToDocNo"].clear(); l.entries.clear(); }
        }
        l.v[key] = v;
        if (!opts.contains(v)) l.errors[key] = QStringLiteral("没有这个选项：%1（%2）").arg(t, opts.join(QStringLiteral(" / ")));
    } else if (key == "accountNo" || key == "balAccountNo") {
        const QString type = l.v.value(key == "accountNo" ? "accountType" : "balAccountType");
        QString no = t, name;
        bool found = t.isEmpty();
        for (const auto& it : m_accounts.value(type))
            if (it.first.compare(t, Qt::CaseInsensitive) == 0 || it.second.compare(t, Qt::CaseInsensitive) == 0) { no = it.first; name = it.second; found = true; break; }
        if (key == "accountNo") {
            const QString oldName = l.v.value("accountName");
            if (no != l.v.value("accountNo")) { l.v["appliesToDocNo"].clear(); l.entries.clear(); }
            l.v["accountName"] = name;
            // BC: the description follows the account's name while nobody typed another one.
            if (l.v.value("description").isEmpty() || l.v.value("description") == oldName) l.v["description"] = name;
            if (found && !no.isEmpty() && type == QStringLiteral("客户") && !openDocs(no)) emit needOpenDocs(no);
        }
        l.v[key] = no;
        if (!found) l.errors[key] = QStringLiteral("找不到%1：%2").arg(typeWord(type), t);
    } else if (key == "appliesToDocNo") {
        l.v[key] = t;
        l.entries.clear();
        checkAppliesTo(row);
    } else if (key == "documentNo") {
        l.v[key] = t;
        if (t.isEmpty()) l.errors[key] = QStringLiteral("单据编号不能为空");
    } else {
        l.v[key] = t;
    }
}

bool JournalModel::setData(const QModelIndex& index, const QVariant& value, int role)
{
    if (!index.isValid() || role != Qt::EditRole || !columns()[index.column()].editable) return false;
    setCells({{index.row(), index.column(), value.toString()}});
    return true;
}

void JournalModel::setCells(const QVector<CellEdit>& edits)
{
    QVector<CellEdit> todo;
    int maxRow = -1;
    for (const CellEdit& e : edits) {
        if (e.row < 0 || e.col < 0 || e.col >= columnCount() || !columns()[e.col].editable) continue;
        const QString key = columns()[e.col].key;
        if (e.row < m_lines.size() && data(index(e.row, e.col), Qt::EditRole).toString() == e.text.trimmed()
            && !m_lines[e.row].errors.contains(key) && !(m_lines[e.row].blank() && !e.text.trimmed().isEmpty()))
            continue;
        if (e.row < m_lines.size() && m_lines[e.row].blank() && e.text.trimmed().isEmpty()) continue;   // clearing a blank line
        todo.append(e);
        maxRow = qMax(maxRow, e.row);
    }
    if (todo.isEmpty()) return;
    snapshot();
    if (maxRow >= m_lines.size()) {
        beginInsertRows({}, m_lines.size(), maxRow);
        while (m_lines.size() <= maxRow) m_lines.append(Line());
        endInsertRows();
    }
    std::stable_sort(todo.begin(), todo.end(), [](const CellEdit& a, const CellEdit& b) { return a.row < b.row; });
    // Rows in order, so a new line's number sees whether the line before it balanced. Within a row: types before accounts.
    static const QStringList order{"postingDate", "documentType", "documentNo", "externalDocumentNo", "accountType", "accountNo", "description",
                                   "currencyCode", "credit", "balAccountType", "balAccountNo", "appliesToDocNo"};
    int i = 0;
    while (i < todo.size()) {
        const int row = todo[i].row;
        QVector<CellEdit> rowEdits;
        while (i < todo.size() && todo[i].row == row) rowEdits.append(todo[i++]);
        std::stable_sort(rowEdits.begin(), rowEdits.end(), [](const CellEdit& a, const CellEdit& b) {
            return order.indexOf(columns()[a.col].key) < order.indexOf(columns()[b.col].key);
        });
        const bool wasBlank = m_lines[row].blank();
        if (wasBlank) initBlank(row);
        for (const CellEdit& e : rowEdits)
            if (!(wasBlank && e.text.trimmed().isEmpty())) setField(row, columns()[e.col].key, e.text);   // empty pasted cells keep the new line's defaults
        emit dataChanged(index(row, 0), index(row, columnCount() - 1));
    }
    ensureTrailingBlank();
    emit headerDataChanged(Qt::Vertical, 0, m_lines.size() - 1);
    changed(todo.size());
}

void JournalModel::deleteRows(QVector<int> rows)
{
    std::sort(rows.begin(), rows.end());
    rows.erase(std::unique(rows.begin(), rows.end()), rows.end());
    rows.erase(std::remove_if(rows.begin(), rows.end(), [this](int r) { return r < 0 || r >= m_lines.size() || m_lines[r].blank(); }), rows.end());
    if (rows.isEmpty()) return;
    snapshot();
    for (int k = rows.size() - 1; k >= 0; --k) {
        beginRemoveRows({}, rows[k], rows[k]);
        m_lines.remove(rows[k]);
        endRemoveRows();
    }
    ensureTrailingBlank();
    emit headerDataChanged(Qt::Vertical, 0, m_lines.size() - 1);
    changed(rows.size());
}

void JournalModel::setApplied(int row, const QString& appliesToDocNo, const QVector<Applied>& entries, double total)
{
    if (row < 0 || row >= m_lines.size() || m_lines[row].blank()) return;
    snapshot();
    Line& l = m_lines[row];
    l.v["appliesToDocNo"] = appliesToDocNo;
    l.entries = entries;
    l.errors.remove("appliesToDocNo");
    if (l.v.value("credit").isEmpty() && total > 0) l.v["credit"] = fmtMoney(total);
    emit dataChanged(index(row, 0), index(row, columnCount() - 1));
    changed(1);
}

void JournalModel::ensureTrailingBlank()
{
    // Exactly one blank line at the end (Excel's empty row below the data); blank lines elsewhere go.
    for (int r = m_lines.size() - 2; r >= 0; --r)
        if (m_lines[r].blank()) {
            beginRemoveRows({}, r, r);
            m_lines.remove(r);
            endRemoveRows();
        }
    if (m_lines.isEmpty() || !m_lines.last().blank()) {
        beginInsertRows({}, m_lines.size(), m_lines.size());
        m_lines.append(Line());
        endInsertRows();
    }
}
