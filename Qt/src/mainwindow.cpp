#include "mainwindow.h"

#include "api.h"
#include "dialogs.h"
#include "model.h"
#include "view.h"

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
#include <QToolButton>
#include <QVBoxLayout>
#include <memory>

static const QString kTemplate = QStringLiteral("收款");

MainWindow::MainWindow(const QString& apiBase)
{
    setWindowTitle(QStringLiteral("收款日记账 — Ledgerline（Qt 试用）"));
    resize(1480, 720);
    m_api = new Api(apiBase, this);
    m_model = new JournalModel(m_api, this);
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
    button(QStringLiteral("新建行"), QStringLiteral("Insert"), &MainWindow::newLine);
    button(QStringLiteral("删除行"), QStringLiteral("Delete"), &MainWindow::deleteLine);
    button(QStringLiteral("核销…"), QStringLiteral("核销分录（BC：Apply Entries），Shift+F11"), &MainWindow::applyEntries);
    button(QStringLiteral("预览过账"), QStringLiteral("看过账会写哪些分录"), &MainWindow::preview);
    button(QStringLiteral("过账"), QStringLiteral("F9"), &MainWindow::post);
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
    statusBar()->addWidget(m_status, 1);
    statusBar()->addPermanentWidget(new QLabel(QStringLiteral("服务器 %1").arg(m_api->base())));

    auto* applyKey = new QAction(this);
    applyKey->setShortcut(QKeySequence(Qt::SHIFT | Qt::Key_F11));
    connect(applyKey, &QAction::triggered, this, &MainWindow::applyEntries);
    auto* postKey = new QAction(this);
    postKey->setShortcut(QKeySequence(Qt::Key_F9));
    connect(postKey, &QAction::triggered, this, &MainWindow::post);
    addAction(applyKey);
    addAction(postKey);

    connect(m_model, &JournalModel::saveState, this, &MainWindow::setStatus);
    connect(m_model, &JournalModel::totalsChanged, this, &MainWindow::updateFooter);
    connect(m_model, &JournalModel::loaded, this, [this] {
        if (!m_view->currentIndex().isValid() && m_model->rowCount() > 0) m_view->goTo(0, m_view->firstEditableColumn());
        m_view->setFocus();
    });
    connect(m_view->selectionModel(), &QItemSelectionModel::currentRowChanged, this, &MainWindow::updateFooter);
    connect(m_view, &JournalView::deleteRequested, this, &MainWindow::deleteLine);
    connect(m_view, &JournalView::insertRequested, this, &MainWindow::newLine);
    connect(m_batch, &QComboBox::activated, this, [this] {
        m_model->setBatch(m_batch->currentText().trimmed());
        m_model->reload();
    });
    connect(m_batch->lineEdit(), &QLineEdit::editingFinished, this, [this] {
        const QString b = m_batch->currentText().trimmed();
        if (b.isEmpty() || b == m_model->batch()) return;
        m_model->setBatch(b);
        m_model->reload();
    });
    connect(m_bank, &QComboBox::currentIndexChanged, this, [this] {
        m_model->setBank(m_bank->currentData().toString());
        m_view->viewport()->update();
    });

    prefetch(QStringLiteral("客户"));
    prefetch(QStringLiteral("总账科目"));
    prefetch(QStringLiteral("供应商"));
    loadBanks();
    loadBatches();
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
        m_model->reload();
    });
}

void MainWindow::loadBanks()
{
    QUrlQuery q;
    q.addQueryItem("type", QStringLiteral("银行账户"));
    m_api->get("journal-accounts", q, this, [this, q](const Api::Reply& r) {
        if (!r.ok) { setStatus(r.error, true); return; }
        QVector<LookupEditor::Item> items;
        m_bank->blockSignals(true);
        m_bank->clear();
        m_bank->addItem(QStringLiteral("（按上一行）"), QString());
        for (const auto& v : r.json.value("rows").toArray()) {
            const QJsonObject o = v.toObject();
            items.append({o.value("no").toString(), o.value("name").toString()});
            m_bank->addItem(o.value("name").toString(), o.value("no").toString());
        }
        m_bank->blockSignals(false);
        m_cache[QStringLiteral("journal-accounts?") + q.toString(QUrl::FullyEncoded)] = items;
        if (m_bank->count() > 1) m_bank->setCurrentIndex(1);
    });
}

void MainWindow::prefetch(const QString& type)
{
    QUrlQuery q;
    q.addQueryItem("type", type);
    const QString key = QStringLiteral("journal-accounts?") + q.toString(QUrl::FullyEncoded);
    m_api->get("journal-accounts", q, this, [this, key](const Api::Reply& r) {
        if (!r.ok) return;
        QVector<LookupEditor::Item> items;
        for (const auto& v : r.json.value("rows").toArray())
            items.append({v.toObject().value("no").toString(), v.toObject().value("name").toString()});
        m_cache[key] = items;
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
    QString docPart = doc.isEmpty() ? QStringLiteral("当前单据：—")
                                    : QStringLiteral("当前单据 %1 余额：<b>%2</b>").arg(doc.toHtmlEscaped(), JournalModel::fmtMoney(bal));
    int saved = 0;
    for (int r = 0; r < m_model->rowCount(); ++r) saved += m_model->isDraft(r) ? 0 : 1;
    m_footer->setText(QStringLiteral("合计 贷方金额：<b>%1</b>　　　%2　　　批总余额：%3　　　%4 行")
                          .arg(JournalModel::fmtMoney(m_model->totalCredit()), docPart, JournalModel::fmtMoney(m_model->totalBalance()))
                          .arg(saved));
}

void MainWindow::reloadKeepingPlace(std::function<void()> then)
{
    const QModelIndex cur = m_view->currentIndex();
    const int row = cur.isValid() ? cur.row() : 0, col = cur.isValid() ? cur.column() : m_view->firstEditableColumn();
    m_model->reload([this, row, col, then] {
        if (m_model->rowCount() > 0) m_view->goTo(qMin(row, m_model->rowCount() - 1), col);
        m_view->setFocus();
        if (then) then();
    });
}

void MainWindow::newLine()
{
    m_view->goTo(m_model->appendDraft(), m_view->firstEditableColumn());
    m_view->setFocus();
}

void MainWindow::deleteLine()
{
    const QModelIndex cur = m_view->currentIndex();
    if (!cur.isValid()) return;
    const int row = cur.row();
    if (m_model->isDraft(row) && m_model->draftEmpty(row)) {
        if (m_model->rowCount() > 1) {
            m_view->goTo(qMax(0, row - 1), cur.column());
            m_model->removeEmptyDraft(m_model->line(row).uid);
        }
        return;
    }
    QMessageBox box(QMessageBox::Question, QStringLiteral("删除行"),
                    QStringLiteral("删除第 %1 行（单据 %2，%3，贷方金额 %4）？")
                        .arg(row + 1)
                        .arg(m_model->value(row, "documentNo"), m_model->value(row, "accountName").isEmpty() ? m_model->value(row, "accountNo")
                                                                                                             : m_model->value(row, "accountName"),
                             m_model->value(row, "credit")),
                    QMessageBox::NoButton, this);
    auto* yes = box.addButton(QStringLiteral("删除"), QMessageBox::AcceptRole);
    box.addButton(QStringLiteral("取消"), QMessageBox::RejectRole);
    box.setDefaultButton(yes);
    box.exec();
    if (box.clickedButton() != yes) { m_view->setFocus(); return; }
    m_model->deleteRow(row);
    if (m_model->rowCount() == 0) m_model->appendDraft();
    m_view->goTo(qMin(row, m_model->rowCount() - 1), cur.column());
    m_view->setFocus();
}

void MainWindow::runSteps(QVector<Step> steps, Done done)
{
    auto list = std::make_shared<QVector<Step>>(std::move(steps));
    auto next = std::make_shared<std::function<void(int)>>();
    *next = [list, next, done](int i) {
        if (i >= list->size()) { done({}); return; }
        (*list)[i]([next, i, done](const QString& err) {
            if (!err.isEmpty()) done(err);
            else (*next)(i + 1);
        });
    };
    (*next)(0);
}

void MainWindow::applyEntries()
{
    m_model->whenIdle([this] {
        const QModelIndex cur = m_view->currentIndex();
        if (!cur.isValid()) return;
        const int row = cur.row();
        const Line& l = m_model->line(row);
        if (l.lineNo == 0) { setStatus(QStringLiteral("先录入并保存这一行，再核销"), true); return; }
        if (m_model->value(row, "accountType") != QStringLiteral("客户")) { setStatus(QStringLiteral("这一行的账户类型不是客户：核销客户分录要先选客户"), true); return; }
        if (m_model->value(row, "accountNo").isEmpty()) { setStatus(QStringLiteral("请先填账户编号（客户）"), true); return; }
        const int lineNo = l.lineNo;
        const QString batch = m_model->batch();
        const QString appliesTo = l.d.value("appliesToDocNo").toString();
        QUrlQuery q;
        q.addQueryItem("template", kTemplate);
        q.addQueryItem("batch", batch);
        q.addQueryItem("lineNo", QString::number(lineNo));
        m_api->get("customer-apply-entries", q, this, [this, lineNo, batch, appliesTo](const Api::Reply& r) {
            if (!r.ok) { QMessageBox::warning(this, QStringLiteral("核销分录"), r.error); return; }
            ApplyDialog dlg(r.json, appliesTo, this);
            if (dlg.exec() != QDialog::Accepted) { m_view->setFocus(); return; }
            const auto picks = dlg.picks();
            const QJsonObject ctx{{"template", kTemplate}, {"batch", batch}, {"lineNo", lineNo}};
            auto toggle = [this, ctx](int entryNo) -> Step {
                return [this, ctx, entryNo](Done d) {
                    QJsonObject p = ctx;
                    p["entryNo"] = entryNo;
                    m_api->run("customer-apply-set-id", p, false, this, [d](const Api::Reply& r) { d(r.ok ? QString() : r.error); });
                };
            };
            auto amount = [this, ctx](int entryNo, double a) -> Step {
                return [this, ctx, entryNo, a](Done d) {
                    QJsonObject body{{"op", "update"}, {"key", QJsonObject{{"entryNo", entryNo}}}, {"values", QJsonObject{{"amountToApply", a}}}, {"params", ctx}};
                    m_api->write("customer-apply-entry", body, this, [d](const Api::Reply& r) { d(r.ok ? QString() : r.error); });
                };
            };
            auto lineDoc = [this, batch, lineNo](const QString& doc) -> Step {
                return [this, batch, lineNo, doc](Done d) {
                    QJsonObject body{{"op", "update"}, {"key", QJsonObject{{"lineNo", lineNo}}}, {"values", QJsonObject{{"appliesToDocNo", doc}}},
                                     {"params", QJsonObject{{"batch", batch}}}};
                    m_api->write("cash-receipt-lines", body, this, [d](const Api::Reply& r) { d(r.ok ? QString() : r.error); });
                };
            };
            auto full = [](const ApplyDialog::Pick& p) { return qAbs(p.amount - p.remaining) < 0.005; };
            QVector<ApplyDialog::Pick> wanted;
            for (const auto& p : picks)
                if (p.amount > 0) wanted.append(p);
            QVector<Step> steps;
            if (wanted.size() == 1 && full(wanted[0])) {
                // One whole document: 核销单据编号 (BC: Applies-to Doc. No.), the marks cleared.
                for (const auto& p : picks)
                    if (p.wasMarked) steps.append(toggle(p.entryNo));
                if (appliesTo != wanted[0].documentNo || !steps.isEmpty()) steps.append(lineDoc(wanted[0].documentNo));
            } else if (wanted.isEmpty()) {
                for (const auto& p : picks)
                    if (p.wasMarked) steps.append(toggle(p.entryNo));
                if (!appliesTo.isEmpty()) steps.append(lineDoc(QString()));
            } else {
                // Several or partial: 核销 ID (BC: Applies-to ID) with an amount to apply per entry.
                for (const auto& p : picks) {
                    if (p.amount > 0) {
                        if (!p.wasMarked && full(p)) steps.append(toggle(p.entryNo));
                        else steps.append(amount(p.entryNo, p.amount));
                    } else if (p.wasMarked) {
                        steps.append(toggle(p.entryNo));
                    }
                }
            }
            if (steps.isEmpty()) { m_view->setFocus(); return; }
            setStatus(QStringLiteral("核销中…"), false);
            runSteps(steps, [this, wanted](const QString& err) {
                reloadKeepingPlace();
                if (!err.isEmpty()) {
                    setStatus(err, true);
                    QMessageBox::warning(this, QStringLiteral("核销分录"), err);
                } else {
                    QStringList docs;
                    for (const auto& p : wanted) docs << p.documentNo;
                    setStatus(wanted.isEmpty() ? QStringLiteral("已取消核销") : QStringLiteral("已核销到 %1").arg(docs.join(QStringLiteral("、"))), false);
                }
            });
        });
    });
}

void MainWindow::preview()
{
    m_model->whenIdle([this] {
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
    m_model->whenIdle([this] {
        const QString batch = m_model->batch();
        int n = 0;
        for (int r = 0; r < m_model->rowCount(); ++r) n += m_model->isDraft(r) ? 0 : 1;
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
            setStatus(msg, false);
            reloadKeepingPlace([this, msg] { QMessageBox::information(this, QStringLiteral("过账"), msg); });
        });
    });
}
