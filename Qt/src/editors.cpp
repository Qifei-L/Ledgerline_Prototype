#include "editors.h"

#include "model.h"
#include "trace.h"
#include "view.h"

#include <QFrame>
#include <QHash>
#include <QHeaderView>
#include <QKeyEvent>
#include <QLabel>
#include <QPainter>
#include <QTimer>
#include <QTreeWidget>
#include <QVBoxLayout>

static constexpr int kMaxShown = 200;
static const QString kArrow = QStringLiteral("  → ");   // typed text, then a suggestion that is not a prefix match (pinyin initials, substring)

LookupEditor::LookupEditor(QWidget* parent) : QLineEdit(parent)
{
    setFrame(false);
    connect(this, &QLineEdit::textEdited, this, &LookupEditor::onEdited);
}

LookupEditor::~LookupEditor()
{
    delete m_popup.data();
}

void LookupEditor::setItems(const QVector<Item>& items)
{
    m_items = items;
    m_loading = false;
    if (popupVisible()) { refilter(); place(); }
}

bool LookupEditor::popupVisible() const
{
    return m_popup && m_popup->isVisible();
}

QVector<int> LookupEditor::matches(const QString& text) const
{
    const QString t = text.trimmed();
    QVector<int> exact, prefix, rest;
    for (int i = 0; i < m_items.size(); ++i) {
        const Item& it = m_items[i];
        if (t.isEmpty()) { rest.append(i); continue; }
        if (it.value.compare(t, Qt::CaseInsensitive) == 0 || it.label.compare(t, Qt::CaseInsensitive) == 0
            || it.alias.compare(t, Qt::CaseInsensitive) == 0) exact.append(i);
        else if (it.value.startsWith(t, Qt::CaseInsensitive) || it.label.startsWith(t, Qt::CaseInsensitive) || it.alias.startsWith(t, Qt::CaseInsensitive))
            prefix.append(i);
        else if (it.value.contains(t, Qt::CaseInsensitive) || it.label.contains(t, Qt::CaseInsensitive)) rest.append(i);
    }
    return exact + prefix + rest;
}

// Excel AutoComplete: while typing, the rest of the best match is shown selected in the cell; Enter / Tab accept it, Backspace
// removes it. A match by number or name prefix completes inline; one by pinyin initials or substring is shown after an arrow.
void LookupEditor::onEdited(const QString& text)
{
    const bool grew = text.size() > m_typed.size();
    m_typed = text;
    if (popupVisible()) { m_all = false; refilter(); place(); }
    if (!grew || text.trimmed().isEmpty() || cursorPosition() != text.size()) return;
    const QString t = text;
    auto inlineTo = [&](const QString& full) {
        setText(t + full.mid(t.size()));
        setSelection(t.size(), full.size() - t.size());
    };
    for (const Item& it : m_items)
        if (it.value.startsWith(t, Qt::CaseInsensitive) && it.value.size() > t.size()) { inlineTo(it.value); return; }
    for (const Item& it : m_items)
        if (it.label.startsWith(t, Qt::CaseInsensitive) && it.label.size() > t.size()) { inlineTo(it.label); return; }
    const QVector<int> m = matches(t);
    if (m.isEmpty()) return;
    const Item& best = m_items[m.first()];
    if (best.value.compare(t, Qt::CaseInsensitive) == 0 || best.label.compare(t, Qt::CaseInsensitive) == 0) return;
    const QString shown = best.label.isEmpty() ? best.value : best.value + ' ' + best.label;
    setText(t + kArrow + shown);
    setSelection(t.size(), kArrow.size() + shown.size());
}

void LookupEditor::openPopup(bool all)
{
    m_all = all;
    if (!isVisible()) { m_wantPopup = true; return; }
    if (!m_popup) {
        m_popup = new QFrame(window());
        m_popup->setFrameShape(QFrame::Box);
        m_popup->setFocusPolicy(Qt::NoFocus);
        m_popup->setAutoFillBackground(true);
        m_popup->setStyleSheet("QFrame { background: white; border: 1px solid #7a8ca5; }");
        auto* lay = new QVBoxLayout(m_popup);
        lay->setContentsMargins(1, 1, 1, 1);
        lay->setSpacing(0);
        m_list = new QTreeWidget(m_popup);
        m_list->setColumnCount(2);
        m_list->setHeaderHidden(true);
        m_list->setRootIsDecorated(false);
        m_list->setUniformRowHeights(true);
        m_list->setFocusPolicy(Qt::NoFocus);
        m_list->setFrameShape(QFrame::NoFrame);
        m_list->setStyleSheet("QTreeWidget { border: none; } QTreeWidget::item:selected { background: #cce4ff; color: black; }");
        m_list->setColumnWidth(0, 120);
        m_list->setHorizontalScrollBarPolicy(Qt::ScrollBarAlwaysOff);
        m_count = new QLabel(m_popup);
        m_count->setStyleSheet("QLabel { color: #666; border: none; border-top: 1px solid #ddd; padding: 2px 6px; }");
        lay->addWidget(m_list);
        lay->addWidget(m_count);
        connect(m_list, &QTreeWidget::itemClicked, this, [this](QTreeWidgetItem* item) {
            setText(item->text(0));
            m_popup->hide();
            emit picked();
        });
    }
    refilter();
    place();
    m_popup->show();
    m_popup->raise();
}

void LookupEditor::refilter()
{
    if (!m_list) return;
    m_shown = matches(m_all ? QString() : m_typed);
    m_list->setUpdatesEnabled(false);
    m_list->clear();
    QList<QTreeWidgetItem*> items;
    QTreeWidgetItem* current = nullptr;
    const QString cur = resolved();
    for (int k = 0; k < m_shown.size() && k < kMaxShown; ++k) {
        const Item& it = m_items[m_shown[k]];
        auto* w = new QTreeWidgetItem(QStringList{it.value, it.label});
        if (!current && it.value.compare(cur, Qt::CaseInsensitive) == 0) current = w;
        items.append(w);
    }
    m_list->addTopLevelItems(items);
    if (!current && !items.isEmpty()) current = items.first();
    if (current) { m_list->setCurrentItem(current); m_list->scrollToItem(current); }
    m_list->setUpdatesEnabled(true);
    if (m_loading && m_items.isEmpty()) m_count->setText(QStringLiteral("加载中…"));
    else if (m_shown.isEmpty()) m_count->setText(QStringLiteral("无匹配"));
    else if (m_shown.size() > kMaxShown) m_count->setText(QStringLiteral("%1 条（显示前 %2 条）").arg(m_shown.size()).arg(kMaxShown));
    else m_count->setText(QStringLiteral("%1 条").arg(m_shown.size()));
}

void LookupEditor::place()
{
    if (!m_popup) return;
    QWidget* host = m_popup->parentWidget();
    const int rowH = qMax(18, fontMetrics().height() + 6);
    const int rows = qBound(1, int(qMin<qsizetype>(m_shown.size(), 12)), 12);
    const int h = rows * rowH + m_count->sizeHint().height() + 4;
    const int w = qMax(width(), 360);
    QPoint p = mapTo(host, QPoint(0, height()));
    if (p.y() + h > host->height()) p.setY(mapTo(host, QPoint(0, 0)).y() - h);
    if (p.x() + w > host->width()) p.setX(qMax(0, host->width() - w));
    m_popup->setGeometry(p.x(), p.y(), w, h);
}

void LookupEditor::step(int by)
{
    const int n = m_list->topLevelItemCount();
    if (n == 0) return;
    int i = m_list->indexOfTopLevelItem(m_list->currentItem());
    i = qBound(0, i + by, n - 1);
    m_list->setCurrentItem(m_list->topLevelItem(i));
    m_list->scrollToItem(m_list->topLevelItem(i));
}

void LookupEditor::acceptCurrent()
{
    // The list (Alt+Down) picks its highlighted row; otherwise the text with its completion stands.
    if (popupVisible() && m_list->currentItem()) setText(m_list->currentItem()->text(0));
    if (m_popup) m_popup->hide();
}

QString LookupEditor::resolved() const
{
    QString t = text().trimmed();
    const QString arrow = kArrow.trimmed();
    if (const int a = t.indexOf(arrow); a >= 0) {
        const QString s = t.mid(a + arrow.size()).trimmed();
        for (const Item& it : m_items)
            if (s == it.value || s.startsWith(it.value + ' ')) return it.value;
        t = t.left(a).trimmed();
    }
    if (t.isEmpty()) return t;
    for (const Item& it : m_items)
        if (it.value.compare(t, Qt::CaseInsensitive) == 0 || it.label.compare(t, Qt::CaseInsensitive) == 0
            || it.alias.compare(t, Qt::CaseInsensitive) == 0) return it.value;
    const QVector<int> m = matches(t);
    return m.size() == 1 ? m_items[m.first()].value : t;   // nothing (or several) match: the text as typed, checked on commit
}

void LookupEditor::keyPressEvent(QKeyEvent* e)
{
    if (e->key() == Qt::Key_Down && (e->modifiers() & Qt::AltModifier)) { openPopup(true); return; }   // Excel data validation list
    if (popupVisible()) {
        switch (e->key()) {
        case Qt::Key_Down: step(1); return;
        case Qt::Key_Up: step(-1); return;
        case Qt::Key_PageDown: step(10); return;
        case Qt::Key_PageUp: step(-10); return;
        default: break;
        }
    }
    QLineEdit::keyPressEvent(e);
}

void LookupEditor::showEvent(QShowEvent* e)
{
    QLineEdit::showEvent(e);
    if (m_wantPopup) { m_wantPopup = false; openPopup(m_all); }
}

void LookupEditor::hideEvent(QHideEvent* e)
{
    if (m_popup) m_popup->hide();
    QLineEdit::hideEvent(e);
}

// ---------------------------------------------------------------- Delegate

Delegate::Delegate(JournalModel* model, JournalView* view, LookupFn lookup)
    : QStyledItemDelegate(view), m_model(model), m_view(view), m_lookup(std::move(lookup))
{
}

QWidget* Delegate::createEditor(QWidget* parent, const QStyleOptionViewItem&, const QModelIndex& index) const
{
    const Column& c = JournalModel::columns()[index.column()];
    QLineEdit* w = nullptr;
    if (c.kind == Kind::Choice || c.kind == Kind::Lookup) {
        auto* e = new LookupEditor(parent);
        if (c.kind == Kind::Choice) {
            QVector<LookupEditor::Item> items;
            static const QHash<QString, QString> initials{{"收付款", "sfk"}, {"退款", "tk"}, {"发票", "fp"}, {"贷项通知单", "dxtzd"}, {"空白", "kb"},
                {"总账科目", "zzkm"}, {"客户", "kh"}, {"供应商", "gys"}, {"银行账户", "yhzh"}};
            for (const QString& o : c.options) items.append({o, QString(), initials.value(o)});
            e->setItems(items);
        } else {
            e->setLoading();
            m_lookup(m_model->lookupFor(index), e);
        }
        auto* self = const_cast<Delegate*>(this);
        connect(e, &LookupEditor::picked, self, [self, e] {
            emit self->commitData(e);
            emit self->closeEditor(e, QAbstractItemDelegate::SubmitModelCache);
        });
        w = e;
    } else {
        w = new QLineEdit(parent);
        w->setFrame(false);
        if (c.kind == Kind::Credit) w->setAlignment(Qt::AlignRight | Qt::AlignVCenter);
    }
    w->setStyleSheet("QLineEdit { background: #fffbe6; padding: 0 3px; }");
    return w;
}

void Delegate::setEditorData(QWidget* editor, const QModelIndex& index) const
{
    // Filled once: a later dataChanged must not overwrite what is being typed.
    if (editor->property("ll_init").toBool()) return;
    editor->setProperty("ll_init", true);
    auto* le = qobject_cast<QLineEdit*>(editor);
    if (!le) return;
    if (m_view->lastTrigger() == QAbstractItemView::AnyKeyPressed) {
        // Excel's Enter mode: the typed key replaces the content; arrow keys commit and move.
        editor->setProperty("ll_edit", false);
        le->clear();
        return;
    }
    // Excel's Edit mode (F2 / double-click): caret at the end, arrow keys move the caret.
    editor->setProperty("ll_edit", true);
    le->setText(index.data(Qt::EditRole).toString());
    QTimer::singleShot(0, le, [le] { le->deselect(); le->end(false); });
    if (auto* lk = qobject_cast<LookupEditor*>(le))
        if (m_view->takeWantList()) lk->openPopup(true);   // only Alt+Down or the ▾ open the list
}

void Delegate::setModelData(QWidget* editor, QAbstractItemModel* model, const QModelIndex& index) const
{
    Trace::commit.start();
    auto* le = qobject_cast<QLineEdit*>(editor);
    if (!le) return;
    QString t = le->text();
    if (auto* lk = qobject_cast<LookupEditor*>(editor)) t = lk->resolved();
    model->setData(index, t, Qt::EditRole);
}

void Delegate::paint(QPainter* p, const QStyleOptionViewItem& option, const QModelIndex& index) const
{
    QStyleOptionViewItem opt(option);
    const bool selected = opt.state & QStyle::State_Selected;
    const bool active = index == m_view->currentIndex();
    opt.state &= ~(QStyle::State_HasFocus | QStyle::State_Selected);
    QStyledItemDelegate::paint(p, opt, index);
    const bool error = !m_model->errorAt(index).isEmpty();
    p->save();
    if (selected && !active) p->fillRect(opt.rect, QColor(33, 115, 70, 38));   // Excel's range fill; the active cell stays white
    if (active) {
        p->setPen(QPen(QColor(0x21, 0x73, 0x46), 2));
        p->drawRect(opt.rect.adjusted(1, 1, -1, -1));
        const Kind kind = JournalModel::columns()[index.column()].kind;
        if (kind == Kind::Choice || kind == Kind::Lookup) {   // Excel's drop-down button of a validation list
            const QRect b(opt.rect.right() - 15, opt.rect.top() + 3, 13, opt.rect.height() - 6);
            p->fillRect(b, QColor(0xe8, 0xea, 0xed));
            p->setPen(QColor(0x44, 0x44, 0x44));
            p->drawText(b, Qt::AlignCenter, QStringLiteral("▾"));
        }
    } else if (error) {
        p->setPen(QPen(QColor(0xd0, 0x10, 0x30), 1));
        p->drawRect(opt.rect.adjusted(0, 0, -1, -1));
    }
    p->restore();
}

bool Delegate::eventFilter(QObject* obj, QEvent* ev)
{
    auto* ed = qobject_cast<QWidget*>(obj);
    if (!ed) return QStyledItemDelegate::eventFilter(obj, ev);
    if (ev->type() == QEvent::Paint && Trace::key.armed) Trace::sample(QStringLiteral("key→editor shown"), Trace::key.take());
    if (ev->type() != QEvent::KeyPress) return QStyledItemDelegate::eventFilter(obj, ev);
    auto* k = static_cast<QKeyEvent*>(ev);
    auto* lk = qobject_cast<LookupEditor*>(ed);
    const bool editMode = ed->property("ll_edit").toBool();
    auto commitAndMove = [&](JournalView::Dir d) {
        if (lk) lk->acceptCurrent();
        emit commitData(ed);
        emit closeEditor(ed, NoHint);
        m_view->navigate(d);
        return true;
    };
    const bool shift = k->modifiers() & Qt::ShiftModifier;
    switch (k->key()) {
    case Qt::Key_Tab: return commitAndMove(JournalView::Right);
    case Qt::Key_Backtab: return commitAndMove(JournalView::Left);
    case Qt::Key_Return:
    case Qt::Key_Enter: return commitAndMove(shift ? JournalView::Up : JournalView::Down);
    case Qt::Key_Escape:
        emit closeEditor(ed, RevertModelCache);
        return true;
    case Qt::Key_F2:
        ed->setProperty("ll_edit", !editMode);
        return true;
    case Qt::Key_Up:
    case Qt::Key_Down:
        if (lk && (lk->popupVisible() || (k->modifiers() & Qt::AltModifier))) return false;   // the list (Alt+Down)   // the drop-down's selection
        if (editMode) return true;
        return commitAndMove(k->key() == Qt::Key_Up ? JournalView::ArrowUp : JournalView::ArrowDown);
    case Qt::Key_Left:
    case Qt::Key_Right:
        if (editMode) return false;
        return commitAndMove(k->key() == Qt::Key_Left ? JournalView::ArrowLeft : JournalView::ArrowRight);
    default:
        return QStyledItemDelegate::eventFilter(obj, ev);
    }
}
