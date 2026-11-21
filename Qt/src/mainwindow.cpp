#include "mainwindow.h"

#include "api.h"
#include "dialogs.h"
#include "trace.h"
#include "view.h"

#include <QCloseEvent>
#include <QComboBox>
#include <QHBoxLayout>
#include <QLabel>
#include <QLineEdit>
#include <QMenu>
#include <QMessageBox>
#include <QPointer>
#include <QPushButton>
#include <QStatusBar>
#include <QTime>
#include <QTimer>
#include <QToolButton>
#include <QVBoxLayout>

static const QString kTemplate = QStringLiteral("收款");

MainWindow::MainWindow(const QString& apiBase)
{
    resize(1480, 720);
    m_api = new Api(apiBase, this);
    m_model = new JournalModel(this);
    m_view = new JournalView(m_model, this);
    m_view->setItemDelegate(new Delegate(m_model, m_view, [this](const LookupSpec& s, LookupEditor* e) { lookup(s, e); }));

    auto* central = new QWidget(this);
    auto* lay = new QVBoxLayout(central);
    lay->setContentsMargins(10, 8, 10, 4);
    lay->setSpacing(6);

    auto* top = new QHBoxLayout;
    auto* title = new QLabel(QStringLiteral("收款日记账"));
    title->setStyleSheet("font-size: 16pt; font-weight: 600; margin-right: 16px;");
    top->addWidget(title);
    top->addWidget(new QLabel(QStringLiteral("批名")));
    m_batch = new QComboBox;
    m_batch->setEditable(true);
    m_batch->setMinimumWidth(140);
    m_batch->addItem(m_model->batch());
    top->addWidget(m_batch);
    top->addSpacing(12);
    top->addWidget(new QLabel(QStringLiteral("对方账户（银行）")));
    m_bank = new QComboBox;
    m_bank->setMinimumWidth(160);
    m_bank->setToolTip(QStringLiteral("新行的对方账户类型 = 银行账户、对方账户编号 = 这个银行账户（BC：批的对方账户）"));
    top->addWidget(m_bank);
    top->addSpacing(16);
    auto button = [&](const QString& text, const QString& tip, auto slot) {
        auto* b = new QPushButton(text);
        b->setToolTip(tip);
        connect(b, &QPushButton::clicked, this, slot);
        top->addWidget(b);
        return b;
    };
    button(QStringLiteral("新建行"), QStringLiteral("到最后的空行"), [this] {
        m_view->goTo(m_model->rowCount() - 1, m_view->firstEditableColumn());
        m_view->setFocus();
    });
    button(QStringLiteral("删除行"), QStringLiteral("Ctrl+-"), &MainWindow::deleteRows);
    button(QStringLiteral("核销…"), QStringLiteral("核销分录（BC：Apply Entries），Shift+F11"), &MainWindow::applyEntries);
    button(QStringLiteral("保存"), QStringLiteral("Ctrl+S：把这一批一次存到服务器"), [this] { save(); });
    button(QStringLiteral("预览过账"), QStringLiteral("先保存，再看过账会写哪些分录"), &MainWindow::preview);
    button(QStringLiteral("过账"), QStringLiteral("先保存，再过账（F9）"), &MainWindow::post);
    top->addStretch(1);
    auto* cols = new QToolButton;
    cols->setText(QStringLiteral("列…"));
    cols->setPopupMode(QToolButton::InstantPopup);
    auto* menu = new QMenu(cols);
    const auto& defs = JournalModel::columns();
    for (int c = 0; c < defs.size(); ++c) {
        if (!defs[c].optional) continue;
        auto* a = menu->addAction(defs[c].title);
        a->setCheckable(true);
        connect(a, &QAction::toggled, this, [this, c](bool on) { m_view->setColumnHidden(c, !on); });
    }
    cols->setMenu(menu);
    top->addWidget(cols);
    lay->addLayout(top);

    lay->addWidget(m_view, 1);
    m_footer = new QLabel;
    m_footer->setStyleSheet("padding: 4px 2px; font-size: 10pt;");
    lay->addWidget(m_footer);
    setCentralWidget(central);

    m_status = new QLabel;
    m_sel = new QLabel;
    statusBar()->addWidget(m_status, 1);
    statusBar()->addPermanentWidget(m_sel);
    statusBar()->addPermanentWidget(new QLabel(QStringLiteral("服务器 %1").arg(m_api->base())));

    auto shortcut = [this](QKeySequence k, auto slot) {
        auto* a = new QAction(this);
        a->setShortcut(k);
        connect(a, &QAction::triggered, this, slot);
        addAction(a);
    };
    shortcut(QKeySequence(Qt::CTRL | Qt::Key_S), [this] { save(); });
    shortcut(QKeySequence(Qt::SHIFT | Qt::Key_F11), &MainWindow::applyEntries);
    shortcut(QKeySequence(Qt::Key_F9), &MainWindow::post);

    m_view->setContextMenuPolicy(Qt::CustomContextMenu);
    connect(m_view, &QWidget::customContextMenuRequested, this, [this](const QPoint& p) {
        QMenu m(this);
        m.addAction(QStringLiteral("剪切\tCtrl+X"), m_view, &JournalView::cutSelection);
        m.addAction(QStringLiteral("复制\tCtrl+C"), m_view, &JournalView::copySelection);
        m.addAction(QStringLiteral("粘贴\tCtrl+V"), m_view, &JournalView::paste);
        m.addAction(QStringLiteral("清除内容\tDelete"), m_view, &JournalView::clearSelection);
        m.addSeparator();
        m.addAction(QStringLiteral("删除行\tCtrl+-"), this, &MainWindow::deleteRows);
        m.addAction(QStringLiteral("核销…"), this, &MainWindow::applyEntries);
        m.exec(m_view->viewport()->mapToGlobal(p));
    });

    connect(m_model, &JournalModel::totalsChanged, this, &MainWindow::updateFooter);
    connect(m_model, &JournalModel::dirtyChanged, this, [this](int n) {
        updateTitle();
        if (n > 0) setStatus(QStringLiteral("未保存（%1 处修改）").arg(n), false);
    });
    connect(m_model, &JournalModel::needOpenDocs, this, [this](const QString& c) { fetchOpenDocs(c); });
    connect(m_view->selectionModel(), &QItemSelectionModel::currentRowChanged, this, &MainWindow::updateFooter);
    connect(m_view->selectionModel(), &QItemSelectionModel::selectionChanged, this, &MainWindow::updateSelectionStats);
    connect(m_view, &JournalView::deleteRowsRequested, this, &MainWindow::deleteRows);
    connect(m_view, &JournalView::saveRequested, this, [this] { save(); });
    connect(m_view, &JournalView::status, this, &MainWindow::setStatus);
    auto switchBatch = [this] {
        const QString b = m_batch->currentText().trimmed();
        if (b.isEmpty() || b == m_loadedBatch) return;
        maybeSave([this, b] {
            m_model->setBatch(b);
            loadLines();
        });
    };
    connect(m_batch, &QComboBox::activated, this, switchBatch);
    connect(m_batch->lineEdit(), &QLineEdit::editingFinished, this, switchBatch);
    connect(m_bank, &QComboBox::currentIndexChanged, this, [this] { m_model->setBank(m_bank->currentData().toString()); });

    for (const QString& t : {QStringLiteral("客户"), QStringLiteral("总账科目"), QStringLiteral("供应商")}) prefetch(t);
    loadBanks();
    loadBatches();
    updateTitle();
}

void MainWindow::updateTitle()
{
    setWindowTitle(QStringLiteral("%1收款日记账 — %2 — Ledgerline（Qt 试用）").arg(m_model->dirty() ? "*" : "", m_model->batch()));
}

void MainWindow::setStatus(const QString& text, bool error)
{
    m_status->setStyleSheet(error ? "color: #b00020; font-weight: 600;" : "color: #2a6b2a;");
    m_status->setText(QTime::currentTime().toString("HH:mm:ss  ") + text);
}

void MainWindow::loadBatches()
{
    m_api->get("cash-receipt-journal-batches", {}, this, [this](const Api::Reply& r) {
        if (!r.ok) { setStatus(r.error, true); return; }
        const QString cur = m_model->batch();
        m_batch->clear();
        QStringList names;
        for (const auto& v : r.json.value("rows").toArray()) names << v.toObject().value("name").toString();
        if (!names.contains(cur)) names.prepend(cur);
        m_batch->addItems(names);
        m_batch->setCurrentText(cur);
        loadLines();
    });
}

void MainWindow::loadLines(std::function<void()> then)
{
    const QString batch = m_model->batch();
    QUrlQuery q;
    q.addQueryItem("batch", batch);
    m_api->get("cash-receipt-lines", q, this, [this, batch, then](const Api::Reply& r) {
        auto done = [this, batch, then](const QJsonArray& rows, const QJsonObject& record, double ms) {
            const QModelIndex cur = m_view->currentIndex();
            m_model->load(rows, record);
            m_loadedBatch = batch;
            m_view->goTo(cur.isValid() ? qMin(cur.row(), m_model->rowCount() - 1) : 0, cur.isValid() ? cur.column() : m_view->firstEditableColumn());
            m_view->setFocus();
            updateTitle();
            setStatus(QStringLiteral("已载入 %1 行（%2 ms）").arg(rows.size()).arg(ms, 0, 'f', 0), false);
            QStringList customers;   // open documents of the customers on the sheet, for 核销单据编号
            for (const auto& v : rows)
                if (v.toObject().value("accountType").toString() == QStringLiteral("客户")) customers << v.toObject().value("accountNo").toString();
            customers.removeDuplicates();
            for (const QString& c : customers) fetchOpenDocs(c);
            if (then) then();
        };
        if (r.ok) { done(r.json.value("rows").toArray(), r.json.value("record").toObject(), r.ms); return; }
        if (!r.error.contains(QStringLiteral("没有日记账批"))) { setStatus(r.error, true); return; }
        // A new batch: no lines; the series' next number from the template's first batch.
        m_api->get("cash-receipt-lines", {}, this, [done](const Api::Reply& r2) { done({}, r2.json.value("record").toObject(), r2.ms); });
    });
}

void MainWindow::loadBanks()
{
    QUrlQuery q;
    q.addQueryItem("type", QStringLiteral("银行账户"));
    m_api->get("journal-accounts", q, this, [this, q](const Api::Reply& r) {
        if (!r.ok) { setStatus(r.error, true); return; }
        QVector<LookupEditor::Item> items;
        QVector<QPair<QString, QString>> pairs;
        m_bank->blockSignals(true);
        m_bank->clear();
        m_bank->addItem(QStringLiteral("（按上一行）"), QString());
        for (const auto& v : r.json.value("rows").toArray()) {
            const QJsonObject o = v.toObject();
            items.append({o.value("no").toString(), o.value("name").toString()});
            pairs.append({o.value("no").toString(), o.value("name").toString()});
            m_bank->addItem(o.value("name").toString(), o.value("no").toString());
        }
        m_bank->blockSignals(false);
        m_cache[QStringLiteral("journal-accounts?") + q.toString(QUrl::FullyEncoded)] = items;
        m_model->setAccounts(QStringLiteral("银行账户"), pairs);
        if (m_bank->count() > 1) m_bank->setCurrentIndex(1);
    });
}

void MainWindow::prefetch(const QString& type)
{
    QUrlQuery q;
    q.addQueryItem("type", type);
    const QString key = QStringLiteral("journal-accounts?") + q.toString(QUrl::FullyEncoded);
    m_api->get("journal-accounts", q, this, [this, key, type](const Api::Reply& r) {
        if (!r.ok) return;
        QVector<LookupEditor::Item> items;
        QVector<QPair<QString, QString>> pairs;
        for (const auto& v : r.json.value("rows").toArray()) {
            items.append({v.toObject().value("no").toString(), v.toObject().value("name").toString()});
            pairs.append({v.toObject().value("no").toString(), v.toObject().value("name").toString()});
        }
        m_cache[key] = items;
        m_model->setAccounts(type, pairs);
    });
}

void MainWindow::fetchOpenDocs(const QString& customerNo, std::function<void(const QVector<OpenDoc>&)> then)
{
    if (customerNo.isEmpty()) return;
    QUrlQuery q;
    q.addQueryItem("customer", customerNo);
    q.addQueryItem("open", "true");
    m_api->get("customer-entries", q, this, [this, customerNo, then](const Api::Reply& r) {
        if (!r.ok) { setStatus(r.error, true); return; }
        QVector<OpenDoc> docs;
        for (const auto& v : r.json.value("rows").toArray()) {
            const QJsonObject o = v.toObject();
            if (o.value("remaining").toDouble() <= 0) continue;   // invoices (what the customer owes)
            docs.append({o.value("entryNo").toInt(), o.value("documentType").toString(), o.value("documentNo").toString(),
                         o.value("postingDate").toString(), o.value("dueDate").toString(), o.value("currency").toString(), o.value("remaining").toDouble()});
        }
        m_model->setOpenDocs(customerNo, docs);
        if (then) then(docs);
    });
}

void MainWindow::lookup(const LookupSpec& spec, LookupEditor* editor)
{
    if (spec.source.isEmpty()) return;
    const QString key = spec.source + '?' + spec.query.toString(QUrl::FullyEncoded);
    auto it = m_cache.constFind(key);
    if (it != m_cache.cend()) editor->setItems(*it);
    if (it != m_cache.cend() && spec.cacheable) return;
    QPointer<LookupEditor> p(editor);
    m_api->get(spec.source, spec.query, this, [this, key, spec, p](const Api::Reply& r) {
        if (!r.ok) { setStatus(r.error, true); return; }
        QVector<LookupEditor::Item> items;
        for (const auto& v : r.json.value("rows").toArray()) {
            const QJsonObject o = v.toObject();
            items.append({o.value(spec.valueKey).toString(), o.value(spec.labelKey).toString()});
        }
        m_cache[key] = items;
        if (p) p->setItems(items);
    });
}

void MainWindow::updateFooter()
{
    const int row = m_view->currentIndex().row();
    QString doc;
    const double bal = m_model->documentBalance(row, &doc);
    const QString docPart = doc.isEmpty() ? QStringLiteral("当前单据：—")
                                          : QStringLiteral("当前单据 %1 余额：<b>%2</b>").arg(doc.toHtmlEscaped(), JournalModel::fmtMoney(bal));
    m_footer->setText(QStringLiteral("合计 贷方金额：<b>%1</b>　　　%2　　　批总余额：%3　　　%4 行")
                          .arg(JournalModel::fmtMoney(m_model->totalCredit()), docPart, JournalModel::fmtMoney(m_model->batchBalance()))
                          .arg(m_model->savedLines()));
}

void MainWindow::updateSelectionStats()
{
    // Excel's status bar: 平均值 / 计数 / 求和 for a selection of more than one cell.
    const QModelIndexList sel = m_view->selectionModel()->selectedIndexes();
    if (sel.size() < 2) { m_sel->clear(); return; }
    int count = 0, nums = 0;
    double sum = 0;
    for (const QModelIndex& i : sel) {
        const QString t = i.data(Qt::DisplayRole).toString();
        if (t.isEmpty()) continue;
        ++count;
        const Kind k = JournalModel::columns()[i.column()].kind;
        if (k != Kind::Credit && k != Kind::Money) continue;
        bool ok = false;
        const double x = JournalModel::parseMoney(t, &ok);
        if (ok) { sum += x; ++nums; }
    }
    m_sel->setText(nums > 0 ? QStringLiteral("平均值：%1　计数：%2　求和：%3　").arg(JournalModel::fmtMoney(sum / nums)).arg(count).arg(JournalModel::fmtMoney(sum))
                            : QStringLiteral("计数：%1　").arg(count));
}

void MainWindow::save(std::function<void()> then)
{
    if (m_saving) return;
    if (m_model->dirty() == 0) { if (then) then(); else setStatus(QStringLiteral("没有要保存的修改"), false); return; }
    m_saving = true;
    setStatus(QStringLiteral("保存中…"), false);
    const QString batch = m_model->batch();
    m_api->run("cash-receipt-replace-lines", QJsonObject{{"batch", batch}, {"lines", m_model->payload()}}, false, this,
               [this, then](const Api::Reply& r) {
                   m_saving = false;
                   Trace::sample(QStringLiteral("save round trip"), r.ms);
                   if (!r.ok) {
                       m_model->markSaveError(r.field, r.error);
                       setStatus(QStringLiteral("没有保存：") + r.error, true);
                       QMessageBox::warning(this, QStringLiteral("保存"), QStringLiteral("没有保存（整批都没写入）：\n") + r.error);
                       return;
                   }
                   const double ms = r.ms;
                   loadLines([this, then, ms] {
                       setStatus(QStringLiteral("已保存（%1 ms）").arg(ms, 0, 'f', 0), false);
                       if (then) then();
                   });
               });
}

void MainWindow::maybeSave(std::function<void()> then)
{
    if (m_model->dirty() == 0) { then(); return; }
    QMessageBox box(QMessageBox::Question, QStringLiteral("未保存的修改"),
                    QStringLiteral("批「%1」有 %2 处修改没有保存。").arg(m_model->batch()).arg(m_model->dirty()), QMessageBox::NoButton, this);
    auto* yes = box.addButton(QStringLiteral("保存"), QMessageBox::AcceptRole);
    auto* no = box.addButton(QStringLiteral("不保存"), QMessageBox::DestructiveRole);
    box.addButton(QStringLiteral("取消"), QMessageBox::RejectRole);
    box.setDefaultButton(yes);
    box.exec();
    if (box.clickedButton() == yes) save(then);
    else if (box.clickedButton() == no) then();
    else m_batch->setCurrentText(m_loadedBatch);
}

void MainWindow::closeEvent(QCloseEvent* e)
{
    if (m_closing || m_model->dirty() == 0) { e->accept(); return; }
    e->ignore();
    maybeSave([this] { m_closing = true; QTimer::singleShot(0, this, &QWidget::close); });
}

void MainWindow::deleteRows()
{
    QVector<int> rows;
    for (int r : m_view->selectedRowList())
        if (!m_model->isBlank(r)) rows.append(r);
    if (rows.isEmpty()) return;
    QMessageBox box(QMessageBox::Question, QStringLiteral("删除行"), QStringLiteral("删除选中的 %1 行？（保存后才写到服务器，Ctrl+Z 可撤销）").arg(rows.size()),
                    QMessageBox::NoButton, this);
    auto* yes = box.addButton(QStringLiteral("删除"), QMessageBox::AcceptRole);
    box.addButton(QStringLiteral("取消"), QMessageBox::RejectRole);
    box.setDefaultButton(yes);
    box.exec();
    if (box.clickedButton() == yes) m_model->deleteRows(rows);
    m_view->setFocus();
}

void MainWindow::applyEntries()
{
    const QModelIndex cur = m_view->currentIndex();
    if (!cur.isValid() || m_model->isBlank(cur.row())) { setStatus(QStringLiteral("先在这一行填客户，再核销"), true); return; }
    const int row = cur.row();
    const Line& l = m_model->line(row);
    if (l.v.value("accountType") != QStringLiteral("客户") || l.v.value("accountNo").isEmpty() || l.errors.contains("accountNo")) {
        setStatus(QStringLiteral("核销客户分录要先选客户（账户类型 = 客户，账户编号）"), true);
        return;
    }
    fetchOpenDocs(l.v.value("accountNo"), [this, row](const QVector<OpenDoc>& docs) {
        if (row >= m_model->rowCount()) return;
        const Line& l = m_model->line(row);
        QJsonArray rows;
        for (const OpenDoc& d : docs) {
            double amt = 0;
            bool marked = false;
            for (const Applied& a : l.entries)
                if (a.entryNo == d.entryNo) { marked = true; amt = a.amount > 0 ? a.amount : d.remaining; }
            rows.append(QJsonObject{{"entryNo", d.entryNo}, {"documentType", d.documentType}, {"documentNo", d.documentNo}, {"postingDate", d.postingDate},
                                    {"dueDate", d.dueDate}, {"currency", d.currency}, {"remaining", d.remaining}, {"marked", marked}, {"amountToApply", amt}});
        }
        const QJsonObject data{{"rows", rows},
                               {"record", QJsonObject{{"applyingDoc", QStringLiteral("第 %1 行 %2").arg(row + 1).arg(l.v.value("documentNo"))},
                                                      {"customerName", l.v.value("accountName")}, {"applnCurrency", QStringLiteral("本位币")}}}};
        ApplyDialog dlg(data, l.v.value("appliesToDocNo"), this);
        if (dlg.exec() != QDialog::Accepted) { m_view->setFocus(); return; }
        QVector<Applied> entries;
        double total = 0;
        for (const auto& p : dlg.picks())
            if (p.amount > 0) {
                entries.append({p.entryNo, p.documentNo, qAbs(p.amount - p.remaining) < 0.005 ? 0.0 : p.amount});
                total += p.amount;
            }
        if (entries.size() == 1 && entries[0].amount == 0) m_model->setApplied(row, entries[0].documentNo, {}, total);   // 核销单据编号
        else m_model->setApplied(row, QString(), entries, total);                                                         // 核销 ID
        m_view->setFocus();
    });
}

void MainWindow::preview()
{
    save([this] {
        const QString batch = m_model->batch();
        m_api->run("journal-post", QJsonObject{{"template", kTemplate}, {"batch", batch}}, true, this, [this, batch](const Api::Reply& r) {
            if (!r.ok) { QMessageBox::warning(this, QStringLiteral("预览过账"), r.error); return; }
            PreviewDialog dlg(r.json.value("preview").toObject().value("tables").toArray(), QStringLiteral("预览过账 — %1").arg(batch), this);
            dlg.exec();
            m_view->setFocus();
        });
    });
}

void MainWindow::post()
{
    save([this] {
        const QString batch = m_model->batch();
        const int n = m_model->savedLines();
        if (n == 0) { setStatus(QStringLiteral("这个批里没有要过账的行"), true); return; }
        if (QMessageBox::question(this, QStringLiteral("过账"), QStringLiteral("要过账批「%1」的 %2 行吗？").arg(batch).arg(n)) != QMessageBox::Yes) {
            m_view->setFocus();
            return;
        }
        m_api->run("journal-post", QJsonObject{{"template", kTemplate}, {"batch", batch}}, false, this, [this](const Api::Reply& r) {
            if (!r.ok) {
                setStatus(r.error, true);
                QMessageBox::warning(this, QStringLiteral("过账"), r.error);
                return;
            }
            const QString msg = r.json.value("result").toObject().value("message").toString();
            loadLines([this, msg] {
                setStatus(msg, false);
                QMessageBox::information(this, QStringLiteral("过账"), msg);
            });
        });
    });
}
