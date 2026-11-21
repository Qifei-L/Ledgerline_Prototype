#include "view.h"

#include "model.h"
#include "trace.h"

#include <QHeaderView>
#include <QKeyEvent>
#include <QTimer>

JournalView::JournalView(JournalModel* model, QWidget* parent) : QTableView(parent), m_model(model)
{
    setModel(model);
    setSelectionMode(QAbstractItemView::SingleSelection);
    setSelectionBehavior(QAbstractItemView::SelectItems);
    setEditTriggers(QAbstractItemView::AnyKeyPressed | QAbstractItemView::EditKeyPressed | QAbstractItemView::DoubleClicked);
    setTabKeyNavigation(true);
    setWordWrap(false);
    setAlternatingRowColors(false);
    setHorizontalScrollMode(QAbstractItemView::ScrollPerPixel);
    verticalHeader()->setSectionResizeMode(QHeaderView::Fixed);
    verticalHeader()->setDefaultSectionSize(26);
    verticalHeader()->setFixedWidth(34);
    verticalHeader()->setDefaultAlignment(Qt::AlignCenter);
    horizontalHeader()->setSectionResizeMode(QHeaderView::Interactive);   // fixed widths: nothing resizes itself while editing
    horizontalHeader()->setStretchLastSection(false);
    horizontalHeader()->setDefaultAlignment(Qt::AlignLeft | Qt::AlignVCenter);
    horizontalHeader()->setHighlightSections(false);
    const auto& cols = JournalModel::columns();
    for (int c = 0; c < cols.size(); ++c) {
        setColumnWidth(c, cols[c].width);
        setColumnHidden(c, cols[c].optional);
    }
}

bool JournalView::editableAt(int col) const
{
    return !isColumnHidden(col) && JournalModel::columns()[col].editable;
}

int JournalView::firstEditableColumn() const
{
    for (int c = 0; c < m_model->columnCount(); ++c)
        if (editableAt(c)) return c;
    return 0;
}

void JournalView::goTo(int row, int col)
{
    const QModelIndex i = m_model->index(row, col);
    setCurrentIndex(i);
    scrollTo(i);
}

void JournalView::moveNext()
{
    const QModelIndex cur = currentIndex();
    if (!cur.isValid()) return;
    for (int c = cur.column() + 1; c < m_model->columnCount(); ++c)
        if (editableAt(c)) { goTo(cur.row(), c); return; }
    if (cur.row() + 1 < m_model->rowCount()) { goTo(cur.row() + 1, firstEditableColumn()); return; }
    if (m_model->isDraft(cur.row()) && m_model->draftEmpty(cur.row())) return;   // no blank lines left behind
    goTo(m_model->appendDraft(), firstEditableColumn());
}

void JournalView::movePrev()
{
    const QModelIndex cur = currentIndex();
    if (!cur.isValid()) return;
    for (int c = cur.column() - 1; c >= 0; --c)
        if (editableAt(c)) { goTo(cur.row(), c); return; }
    if (cur.row() == 0) return;
    for (int c = m_model->columnCount() - 1; c >= 0; --c)
        if (editableAt(c)) { goTo(cur.row() - 1, c); return; }
}

void JournalView::moveVertical(int by)
{
    const QModelIndex cur = currentIndex();
    if (!cur.isValid()) return;
    const int r = qBound(0, cur.row() + by, m_model->rowCount() - 1);
    goTo(r, cur.column());
}

bool JournalView::edit(const QModelIndex& index, EditTrigger trigger, QEvent* event)
{
    m_lastTrigger = trigger;
    return QTableView::edit(index, trigger, event);
}

void JournalView::keyPressEvent(QKeyEvent* e)
{
    if (state() == EditingState) { QTableView::keyPressEvent(e); return; }
    Trace::key.start();
    Trace::nav.start();
    switch (e->key()) {
    case Qt::Key_Tab: moveNext(); break;
    case Qt::Key_Backtab: movePrev(); break;
    case Qt::Key_Return:
    case Qt::Key_Enter:
        if (currentIndex().isValid() && (m_model->flags(currentIndex()) & Qt::ItemIsEditable)) edit(currentIndex(), EditKeyPressed, nullptr);
        else moveNext();
        break;
    case Qt::Key_Delete: Trace::nav.armed = false; emit deleteRequested(); break;
    case Qt::Key_Insert: emit insertRequested(); break;
    default: QTableView::keyPressEvent(e);
    }
    if (state() == EditingState) Trace::nav.armed = false;
    else Trace::key.armed = false;
}

void JournalView::paintEvent(QPaintEvent* e)
{
    QTableView::paintEvent(e);
    if (Trace::commit.armed) Trace::sample(QStringLiteral("commit→grid repainted"), Trace::commit.take());
    if (Trace::reply.armed) Trace::sample(QStringLiteral("reply merged→grid repainted"), Trace::reply.take());
    if (Trace::nav.armed) Trace::sample(QStringLiteral("nav key→grid repainted"), Trace::nav.take());
}

void JournalView::currentChanged(const QModelIndex& current, const QModelIndex& previous)
{
    QTableView::currentChanged(current, previous);
    if (previous.isValid() && previous.row() != current.row() && previous.row() < m_model->rowCount()
        && m_model->isDraft(previous.row()) && m_model->draftEmpty(previous.row())) {
        const quint64 uid = m_model->line(previous.row()).uid;
        QTimer::singleShot(0, m_model, [m = m_model, uid] { m->removeEmptyDraft(uid); });
    }
}

void JournalView::closeEditor(QWidget* editor, QAbstractItemDelegate::EndEditHint hint)
{
    QTableView::closeEditor(editor, QAbstractItemDelegate::NoHint);
    switch (hint) {
    case QAbstractItemDelegate::EditNextItem:
    case QAbstractItemDelegate::SubmitModelCache:
        moveNext();
        break;
    case QAbstractItemDelegate::EditPreviousItem:
        movePrev();
        break;
    default:
        break;
    }
}
