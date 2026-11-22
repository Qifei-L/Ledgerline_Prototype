// 收款单: the simplest entry table, the same as the web sample (receipt-table.html).
// Every cell is a plain input box; Tab right, Enter down; typing in the last row adds a row;
// 客户 has a searchable drop-down; a used row left with a required cell empty shows it red.
#include <QApplication>
#include <QCompleter>
#include <QHeaderView>
#include <QKeyEvent>
#include <QLabel>
#include <QLineEdit>
#include <QLocale>
#include <QStringListModel>
#include <QStyle>
#include <QTableWidget>
#include <QTimer>
#include <QVBoxLayout>
#include <QWidget>

enum Col { Date, Customer, Amount, Invoice, Memo, ColCount };
static const bool kRequired[ColCount] = { true, true, true, false, false };

class Sheet : public QWidget {
public:
    Sheet() {
        setWindowTitle("收款单 — Ledgerline（Qt 简单版）");
        auto* title = new QLabel("收款单");
        title->setStyleSheet("font-size: 20px; font-weight: 600;");

        table = new QTableWidget(0, ColCount);
        table->setHorizontalHeaderLabels({ "日期 *", "客户 *", "金额 *", "发票", "摘要" });
        table->verticalHeader()->hide();
        table->setSelectionMode(QAbstractItemView::NoSelection);
        table->setFocusPolicy(Qt::NoFocus);
        table->setEditTriggers(QAbstractItemView::NoEditTriggers);
        table->horizontalHeader()->setHighlightSections(false);
        table->horizontalHeader()->setDefaultAlignment(Qt::AlignLeft | Qt::AlignVCenter);
        table->verticalHeader()->setDefaultSectionSize(30);
        const int widths[ColCount] = { 130, 280, 120, 120, 260 };
        for (int c = 0; c < ColCount; ++c) table->setColumnWidth(c, widths[c]);
        table->horizontalHeader()->setStretchLastSection(true);
        table->setStyleSheet(
            "QTableWidget { gridline-color: #cccccc; border: 1px solid #cccccc; }"
            "QHeaderView::section { background: #f3f3f3; padding: 6px 8px; border: 0; border-right: 1px solid #cccccc;"
            "  border-bottom: 1px solid #cccccc; font-weight: 600; }"
            "QLineEdit { border: 0; padding: 0 8px; background: transparent; }"
            "QLineEdit[missing=\"true\"] { background: #fde2e2; }");

        total = new QLabel("合计：0.00");
        total->setStyleSheet("font-weight: 600; padding: 6px 2px;");

        // 50 customers, searched by code or any part of the name.
        QStringList names = {
            "Angkor Build Co., Ltd.", "Phnom Penh Fresh Mart", "Bangkok Import Co., Ltd.", "Siem Reap Hotel Supply", "Mekong Trading",
            "Battambang Rice Mill", "Kampot Pepper Export", "Sihanoukville Port Logistics", "Golden Cement Co., Ltd.", "Royal Garment Factory",
            "Tonle Sap Fisheries", "Lucky Supermarket", "Aeon Mall Phnom Penh", "Chip Mong Group", "Prince Real Estate",
            "Smart Axiata", "Cellcard", "ABA Leasing", "Vattanac Properties", "Khmer Brewery",
            "Cambodia Beverage Co.", "Hanuman Beverages", "Coca-Cola Cambodia", "Sokha Hotels", "NagaWorld Resort",
            "金边建材贸易", "暹粒五星酒店", "西港物流中心", "柬华五金批发", "吴哥电子商城",
            "湄公河食品", "百达塑料制品", "金塔家具厂", "新世纪超市", "大华纺织",
            "Saigon Steel JSC", "Hanoi Packaging Co.", "Da Nang Seafood", "Thai Union Foods", "Siam Paper Co.",
            "Chiang Mai Crafts", "Pattaya Resort Group", "Vientiane Coffee", "Yangon Textiles", "Kuala Lumpur Electric",
            "Singapore Marine Supply", "Jakarta Rubber Ltd.", "Manila Printing Press", "Shenzhen Electronics", "Guangzhou Hardware Co." };
        for (int i = 0; i < names.size(); ++i)
            customers << QString("C%1 %2").arg((i + 1) * 10, 5, 10, QChar('0')).arg(names[i]);
        customerModel = new QStringListModel(customers, this);

        auto* lay = new QVBoxLayout(this);
        lay->addWidget(title);
        lay->addWidget(table, 1);
        lay->addWidget(total);
        resize(1000, 420);

        for (int i = 0; i < 5; ++i) addRow();
        connect(qApp, &QApplication::focusChanged, this, [this] { QTimer::singleShot(0, this, [this] { checkRequired(); }); });
        QTimer::singleShot(0, this, [this] { cell(0, Date)->setFocus(); });
    }

protected:
    bool eventFilter(QObject* obj, QEvent* ev) override {
        auto* edit = qobject_cast<QLineEdit*>(obj);
        if (edit && ev->type() == QEvent::KeyPress) {
            auto* k = static_cast<QKeyEvent*>(ev);
            auto* popup = edit->completer() ? edit->completer()->popup() : nullptr;
            bool listOpen = popup && popup->isVisible();
            if ((k->key() == Qt::Key_Return || k->key() == Qt::Key_Enter) && !listOpen) {
                // Enter down, Shift+Enter up.
                auto [row, col] = posOf(edit);
                int next = row + ((k->modifiers() & Qt::ShiftModifier) ? -1 : 1);
                if (next >= 0 && next < table->rowCount()) cell(next, col)->setFocus();
                return true;
            }
        }
        if (edit && ev->type() == QEvent::FocusIn && edit->completer()
            && static_cast<QFocusEvent*>(ev)->reason() != Qt::PopupFocusReason
            && static_cast<QFocusEvent*>(ev)->reason() != Qt::ActiveWindowFocusReason) {
            // The customer list opens when the cell is entered (not when focus comes back from the list itself),
            // filtered by what is already there.
            QTimer::singleShot(0, edit, [edit] {
                edit->completer()->setCompletionPrefix(edit->text());
                edit->completer()->complete();
            });
        }
        return QWidget::eventFilter(obj, ev);
    }

private:
    QTableWidget* table;
    QLabel* total;
    QStringList customers;
    QStringListModel* customerModel;

    QLineEdit* cell(int row, int col) const { return static_cast<QLineEdit*>(table->cellWidget(row, col)); }

    std::pair<int, int> posOf(QLineEdit* e) const {
        for (int r = 0; r < table->rowCount(); ++r)
            for (int c = 0; c < ColCount; ++c)
                if (cell(r, c) == e) return { r, c };
        return { -1, -1 };
    }

    void addRow() {
        int row = table->rowCount();
        table->insertRow(row);
        for (int c = 0; c < ColCount; ++c) {
            auto* e = new QLineEdit;
            e->setFrame(false);
            if (c == Amount) e->setAlignment(Qt::AlignRight | Qt::AlignVCenter);
            if (c == Customer) {
                auto* comp = new QCompleter(customerModel, e);
                comp->setCaseSensitivity(Qt::CaseInsensitive);
                comp->setFilterMode(Qt::MatchContains);      // code or any part of the name
                comp->setCompletionMode(QCompleter::PopupCompletion);
                comp->setMaxVisibleItems(10);
                e->setCompleter(comp);
            }
            e->installEventFilter(this);
            connect(e, &QLineEdit::textEdited, this, [this, e] {
                if (posOf(e).first == table->rowCount() - 1) addRow();   // typing in the last row adds a row
                if (!e->text().trimmed().isEmpty()) setMissing(e, false);
                updateTotal();
            });
            connect(e, &QLineEdit::textChanged, this, [this] { updateTotal(); });
            table->setCellWidget(row, c, e);
        }
        // Tab goes left to right, row after row.
        QWidget* prev = row > 0 ? cell(row - 1, ColCount - 1) : nullptr;
        for (int c = 0; c < ColCount; ++c) {
            if (prev) QWidget::setTabOrder(prev, cell(row, c));
            prev = cell(row, c);
        }
    }

    void setMissing(QLineEdit* e, bool on) {
        if (e->property("missing").toBool() == on) return;
        e->setProperty("missing", on);
        e->style()->unpolish(e);
        e->style()->polish(e);
    }

    // A row someone typed in and has left shows its empty required cells in red; empty rows and the current row don't.
    void checkRequired() {
        auto* focused = qobject_cast<QLineEdit*>(QApplication::focusWidget());
        int current = focused ? posOf(focused).first : -1;
        for (int r = 0; r < table->rowCount(); ++r) {
            bool used = false;
            for (int c = 0; c < ColCount; ++c) used |= !cell(r, c)->text().trimmed().isEmpty();
            for (int c = 0; c < ColCount; ++c)
                setMissing(cell(r, c), used && r != current && kRequired[c] && cell(r, c)->text().trimmed().isEmpty());
        }
    }

    void updateTotal() {
        double sum = 0;
        for (int r = 0; r < table->rowCount(); ++r) {
            bool ok = false;
            double v = QString(cell(r, Amount)->text()).remove(',').toDouble(&ok);
            if (ok) sum += v;
        }
        total->setText("合计：" + QLocale(QLocale::English).toString(sum, 'f', 2));
    }
};

int main(int argc, char** argv) {
    QApplication app(argc, argv);
    QFont f("Microsoft YaHei UI", 10);
    app.setFont(f);
    Sheet s;
    s.show();
    return app.exec();
}
