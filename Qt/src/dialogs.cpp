#include "dialogs.h"

#include "model.h"

#include <QDialogButtonBox>
#include <QHeaderView>
#include <QLabel>
#include <QPushButton>
#include <QTabWidget>
#include <QTableWidget>
#include <QVBoxLayout>

enum ApplyCol { CMark, CType, CDoc, CDate, CDue, CCur, CRemaining, CApply, CCount };

static QTableWidgetItem* ro(const QString& text, bool right = false)
{
    auto* it = new QTableWidgetItem(text);
    it->setFlags(Qt::ItemIsEnabled | Qt::ItemIsSelectable);
    if (right) it->setTextAlignment(Qt::AlignRight | Qt::AlignVCenter);
    return it;
}

static double parseAmount(QString s)
{
    s.remove(',').remove(' ');
    return s.toDouble();
}

ApplyDialog::ApplyDialog(const QJsonObject& data, const QString& appliesToDocNo, QWidget* parent) : QDialog(parent)
{
    setWindowTitle(QStringLiteral("核销分录"));
    resize(820, 420);
    const QJsonObject rec = data.value("record").toObject();
    auto* lay = new QVBoxLayout(this);
    auto* head = new QLabel(QStringLiteral("<b>%1</b>　客户：%2　核销币种：%3<br>勾选要核销的发票（空格键勾选），「本次核销」可以改成部分金额。")
                                .arg(rec.value("applyingDoc").toString().toHtmlEscaped(), rec.value("customerName").toString().toHtmlEscaped(),
                                     rec.value("applnCurrency").toString().toHtmlEscaped()));
    lay->addWidget(head);

    m_table = new QTableWidget(this);
    m_table->setColumnCount(CCount);
    m_table->setHorizontalHeaderLabels({"核销", "单据类型", "单据编号", "过账日期", "到期日", "币种", "剩余金额", "本次核销"});
    m_table->verticalHeader()->hide();
    m_table->verticalHeader()->setDefaultSectionSize(26);
    m_table->setSelectionMode(QAbstractItemView::SingleSelection);
    m_table->setEditTriggers(QAbstractItemView::AnyKeyPressed | QAbstractItemView::EditKeyPressed | QAbstractItemView::DoubleClicked);
    const int widths[CCount] = {48, 80, 110, 96, 96, 56, 120, 120};
    for (int c = 0; c < CCount; ++c) m_table->setColumnWidth(c, widths[c]);
    const QJsonArray rows = data.value("rows").toArray();
    m_table->setRowCount(rows.size());
    m_filling = true;
    for (int r = 0; r < rows.size(); ++r) {
        const QJsonObject o = rows[r].toObject();
        const double remaining = qAbs(o.value("remaining").toDouble());
        const bool marked = o.value("marked").toBool();
        const bool byDoc = !appliesToDocNo.isEmpty() && o.value("documentNo").toString() == appliesToDocNo;
        auto* mark = new QTableWidgetItem;
        mark->setFlags(Qt::ItemIsEnabled | Qt::ItemIsSelectable | Qt::ItemIsUserCheckable);
        mark->setCheckState(marked || byDoc ? Qt::Checked : Qt::Unchecked);
        mark->setData(Qt::UserRole, o.value("entryNo").toInt());
        mark->setData(Qt::UserRole + 1, marked);
        mark->setData(Qt::UserRole + 2, remaining);
        m_table->setItem(r, CMark, mark);
        m_table->setItem(r, CType, ro(o.value("documentType").toString()));
        m_table->setItem(r, CDoc, ro(o.value("documentNo").toString()));
        m_table->setItem(r, CDate, ro(o.value("postingDate").toString()));
        m_table->setItem(r, CDue, ro(o.value("dueDate").toString()));
        m_table->setItem(r, CCur, ro(o.value("currency").toString()));
        m_table->setItem(r, CRemaining, ro(JournalModel::fmtMoney(remaining), true));
        double amt = marked ? qAbs(o.value("amountToApply").toDouble()) : byDoc ? remaining : 0;
        auto* apply = new QTableWidgetItem(amt > 0 ? JournalModel::fmtMoney(amt) : QString());
        apply->setTextAlignment(Qt::AlignRight | Qt::AlignVCenter);
        apply->setBackground(QColor(0xff, 0xfb, 0xe6));
        m_table->setItem(r, CApply, apply);
    }
    m_filling = false;
    connect(m_table, &QTableWidget::itemChanged, this, [this](QTableWidgetItem* it) {
        if (m_filling) return;
        m_filling = true;
        const int r = it->row();
        auto* mark = m_table->item(r, CMark);
        auto* apply = m_table->item(r, CApply);
        const double remaining = mark->data(Qt::UserRole + 2).toDouble();
        if (it->column() == CMark) {
            apply->setText(mark->checkState() == Qt::Checked ? JournalModel::fmtMoney(remaining) : QString());
        } else if (it->column() == CApply) {
            const double a = qMin(qAbs(parseAmount(apply->text())), remaining);
            apply->setText(a > 0 ? JournalModel::fmtMoney(a) : QString());
            mark->setCheckState(a > 0 ? Qt::Checked : Qt::Unchecked);
        }
        m_filling = false;
        updateTotal();
    });
    lay->addWidget(m_table, 1);

    m_total = new QLabel(this);
    m_total->setAlignment(Qt::AlignRight);
    lay->addWidget(m_total);
    auto* buttons = new QDialogButtonBox(QDialogButtonBox::Ok | QDialogButtonBox::Cancel, this);
    buttons->button(QDialogButtonBox::Ok)->setText(QStringLiteral("确定"));
    buttons->button(QDialogButtonBox::Cancel)->setText(QStringLiteral("取消"));
    connect(buttons, &QDialogButtonBox::accepted, this, &QDialog::accept);
    connect(buttons, &QDialogButtonBox::rejected, this, &QDialog::reject);
    lay->addWidget(buttons);
    updateTotal();
    if (rows.isEmpty()) m_total->setText(QStringLiteral("这个客户没有可核销的未结清分录。"));
    m_table->setFocus();
    if (!rows.isEmpty()) m_table->setCurrentCell(0, CMark);
}

void ApplyDialog::updateTotal()
{
    double t = 0;
    int n = 0;
    for (int r = 0; r < m_table->rowCount(); ++r)
        if (m_table->item(r, CMark)->checkState() == Qt::Checked) { t += parseAmount(m_table->item(r, CApply)->text()); ++n; }
    m_total->setText(QStringLiteral("已选 %1 条，本次核销合计：<b>%2</b>").arg(n).arg(JournalModel::fmtMoney(t)));
}

QVector<ApplyDialog::Pick> ApplyDialog::picks() const
{
    QVector<Pick> out;
    for (int r = 0; r < m_table->rowCount(); ++r) {
        auto* mark = m_table->item(r, CMark);
        const bool on = mark->checkState() == Qt::Checked;
        out.append({mark->data(Qt::UserRole).toInt(), m_table->item(r, CDoc)->text(), mark->data(Qt::UserRole + 2).toDouble(),
                    on ? parseAmount(m_table->item(r, CApply)->text()) : 0.0, mark->data(Qt::UserRole + 1).toBool()});
    }
    return out;
}

PreviewDialog::PreviewDialog(const QJsonArray& tables, const QString& title, QWidget* parent) : QDialog(parent)
{
    setWindowTitle(title);
    resize(960, 480);
    auto* lay = new QVBoxLayout(this);
    auto* tabs = new QTabWidget(this);
    for (const auto& tv : tables) {
        const QJsonObject t = tv.toObject();
        const QJsonArray cols = t.value("columns").toArray();
        const QJsonArray rows = t.value("rows").toArray();
        auto* w = new QTableWidget(rows.size(), cols.size(), tabs);
        w->verticalHeader()->hide();
        w->verticalHeader()->setDefaultSectionSize(24);
        w->setEditTriggers(QAbstractItemView::NoEditTriggers);
        QStringList heads;
        for (const auto& c : cols) heads << c.toObject().value("title").toString();
        w->setHorizontalHeaderLabels(heads);
        for (int r = 0; r < rows.size(); ++r) {
            const QJsonObject o = rows[r].toObject();
            for (int c = 0; c < cols.size(); ++c) {
                const QJsonObject col = cols[c].toObject();
                const QJsonValue v = o.value(col.value("key").toString());
                const bool money = col.value("kind").toString() == "money";
                QString s = v.isDouble() ? (money ? JournalModel::fmtMoney(v.toDouble()) : QString::number(v.toDouble())) : v.toString();
                if (money && v.isDouble() && qAbs(v.toDouble()) < 0.005) s.clear();
                w->setItem(r, c, ro(s, money));
            }
        }
        w->resizeColumnsToContents();
        tabs->addTab(w, QStringLiteral("%1（%2）").arg(t.value("title").toString()).arg(rows.size()));
    }
    lay->addWidget(tabs, 1);
    auto* buttons = new QDialogButtonBox(QDialogButtonBox::Close, this);
    buttons->button(QDialogButtonBox::Close)->setText(QStringLiteral("关闭"));
    connect(buttons, &QDialogButtonBox::rejected, this, &QDialog::reject);
    lay->addWidget(buttons);
}
