#include "view.h"

#include "model.h"
#include "trace.h"

#include <QApplication>
#include <QClipboard>
#include <QHeaderView>
#include <QKeyEvent>
#include <QMouseEvent>

JournalView::JournalView(JournalModel* model, QWidget* parent) : QTableView(parent), m_model(model)
{
    setModel(model);
    setSelectionMode(QAbstractItemView::ExtendedSelection);
    setSelectionBehavior(QAbstractItemView::SelectItems);
    setEditTriggers(QAbstractItemView::AnyKeyPressed | QAbstractItemView::EditKeyPressed | QAbstractItemView::DoubleClicked);
    setTabKeyNavigation(true);
    setWordWrap(false);
    setHorizontalScrollMode(QAbstractItemView::ScrollPerPixel);
    verticalHeader()->setSectionResizeMode(QHeaderView::Fixed);
    verticalHeader()->setDefaultSectionSize(24);
    verticalHeader()->setFixedWidth(34);
    verticalHeader()->setDefaultAlignment(Qt::AlignCenter);
    horizontalHeader()->setSectionResizeMode(QHeaderView::Interactive);   // drag the header edges; nothing resizes itself
    horizontalHeader()->setStretchLastSection(false);
    horizontalHeader()->setDefaultAlignment(Qt::AlignLeft | Qt::AlignVCenter);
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

QVector<int> JournalView::visibleColumns() const
{
    QVector<int> v;
    for (int c = 0; c < m_model->columnCount(); ++c)
        if (!isColumnHidden(c)) v.append(c);
    return v;
}

int JournalView::firstEditableColumn() const
{
    for (int c = 0; c < m_model->columnCount(); ++c)
        if (editableAt(c)) return c;
    return 0;
}

void JournalView::goTo(int row, int col)
{
    const QModelIndex i = m_model->index(qBound(0, row, m_model->rowCount() - 1), col);
    selectionModel()->setCurrentIndex(i, QItemSelectionModel::ClearAndSelect);
    scrollTo(i);
}

void JournalView::navigate(Dir d)
{
    const QModelIndex cur = currentIndex();
    if (!cur.isValid()) return;
    const int r = cur.row(), c = cur.column(), last = m_model->rowCount() - 1;
    const QVector<int> vis = visibleColumns();
    const int vi = vis.indexOf(c);
    switch (d) {
    case Right:
    case Left: {
        if (m_tabStart < 0) m_tabStart = c;
        const int step = d == Right ? 1 : -1;
        for (int cc = c + step; cc >= 0 && cc < m_model->columnCount(); cc += step)
            if (editableAt(cc)) { goTo(r, cc); return; }
        // past the row's last editable cell: the next row (a protected Excel sheet's Tab)
        if (d == Right && r < last) { m_tabStart = -1; goTo(r + 1, firstEditableColumn()); }
        return;
    }
    case Down:
    case Up: {
        const int col = m_tabStart >= 0 ? m_tabStart : c;
        m_tabStart = -1;
        goTo(d == Down ? qMin(r + 1, last) : qMax(r - 1, 0), col);
        return;
    }
    case ArrowDown: m_tabStart = -1; goTo(qMin(r + 1, last), c); return;
    case ArrowUp: m_tabStart = -1; goTo(qMax(r - 1, 0), c); return;
    case ArrowRight: m_tabStart = -1; if (vi + 1 < vis.size()) goTo(r, vis[vi + 1]); return;
    case ArrowLeft: m_tabStart = -1; if (vi > 0) goTo(r, vis[vi - 1]); return;
    }
}

bool JournalView::edit(const QModelIndex& index, EditTrigger trigger, QEvent* event)
{
    m_lastTrigger = trigger;
    return QTableView::edit(index, trigger, event);
}

QVector<int> JournalView::selectedRowList() const
{
    QVector<int> rows;
    for (const QModelIndex& i : selectionModel()->selectedIndexes())
        if (!rows.contains(i.row())) rows.append(i.row());
    if (rows.isEmpty() && currentIndex().isValid()) rows.append(currentIndex().row());
    return rows;
}

void JournalView::copySelection()
{
    const QModelIndexList sel = selectionModel()->selectedIndexes();
    if (sel.isEmpty()) return;
    int r0 = INT_MAX, r1 = -1;
    for (const QModelIndex& i : sel) { r0 = qMin(r0, i.row()); r1 = qMax(r1, i.row()); }
    QVector<int> cols;
    for (int c : visibleColumns())
        for (const QModelIndex& i : sel)
            if (i.column() == c) { cols.append(c); break; }
    QString out;
    for (int r = r0; r <= r1; ++r) {
        QStringList cells;
        for (int c : cols) {
            const QModelIndex i = m_model->index(r, c);
            cells << (selectionModel()->isSelected(i) ? i.data(Qt::DisplayRole).toString() : QString());
        }
        out += cells.join('\t') + "\r\n";
    }
    QApplication::clipboard()->setText(out);
    emit status(QStringLiteral("已复制 %1 行 × %2 列").arg(r1 - r0 + 1).arg(cols.size()), false);
}

void JournalView::clearSelection()
{
    QVector<CellEdit> edits;
    for (const QModelIndex& i : selectionModel()->selectedIndexes())
        if (JournalModel::columns()[i.column()].editable) edits.append({i.row(), i.column(), QString()});
    m_model->setCells(edits);
}

void JournalView::cutSelection()
{
    copySelection();
    clearSelection();
}

void JournalView::paste()
{
    QString text = QApplication::clipboard()->text();
    if (text.isEmpty() || !currentIndex().isValid()) return;
    text.replace("\r\n", "\n");
    if (text.endsWith('\n')) text.chop(1);
    QVector<QStringList> rows;
    for (const QString& line : text.split('\n')) rows.append(line.split('\t'));
    QVector<CellEdit> edits;
    const QModelIndexList sel = selectionModel()->selectedIndexes();
    if (rows.size() == 1 && rows[0].size() == 1 && sel.size() > 1) {
        // one value into a selected range: every selected cell (Excel)
        for (const QModelIndex& i : sel) edits.append({i.row(), i.column(), rows[0][0]});
    } else {
        const QVector<int> vis = visibleColumns();
        const int r0 = currentIndex().row(), v0 = vis.indexOf(currentIndex().column());
        for (int r = 0; r < rows.size(); ++r)
            for (int c = 0; c < rows[r].size() && v0 + c < vis.size(); ++c)
                edits.append({r0 + r, vis[v0 + c], rows[r][c]});   // read-only columns are skipped by the model
        const int lastRow = r0 + rows.size() - 1, lastCol = vis[qMin(vis.size() - 1, v0 + int(rows[0].size()) - 1)];
        m_model->setCells(edits);
        selectionModel()->select(QItemSelection(m_model->index(r0, currentIndex().column()), m_model->index(lastRow, lastCol)),
                                 QItemSelectionModel::ClearAndSelect);
        emit status(QStringLiteral("已粘贴 %1 行").arg(rows.size()), false);
        return;
    }
    m_model->setCells(edits);
}

void JournalView::keyPressEvent(QKeyEvent* e)
{
    if (state() == EditingState) { QTableView::keyPressEvent(e); return; }
    Trace::key.start();
    Trace::nav.start();
    const bool ctrl = e->modifiers() & Qt::ControlModifier, shift = e->modifiers() & Qt::ShiftModifier;
    bool handled = true;
    const bool listColumn = currentIndex().isValid() && (JournalModel::columns()[currentIndex().column()].kind == Kind::Choice
                                                         || JournalModel::columns()[currentIndex().column()].kind == Kind::Lookup);
    if ((e->modifiers() & Qt::AltModifier) && e->key() == Qt::Key_Down && listColumn) {
        m_wantList = true;
        edit(currentIndex(), EditKeyPressed, nullptr);
        Trace::nav.armed = false;
        return;
    }
    if (ctrl) {
        switch (e->key()) {
        case Qt::Key_C: copySelection(); break;
        case Qt::Key_X: cutSelection(); break;
        case Qt::Key_V: paste(); break;
        case Qt::Key_Z: if (!m_model->undo()) emit status(QStringLiteral("没有可撤销的操作"), false); break;
        case Qt::Key_S: emit saveRequested(); break;
        case Qt::Key_Minus: emit deleteRowsRequested(); break;
        default: handled = false;
        }
    } else {
        switch (e->key()) {
        case Qt::Key_Tab: navigate(Right); break;
        case Qt::Key_Backtab: navigate(Left); break;
        case Qt::Key_Return:
        case Qt::Key_Enter: navigate(shift ? Up : Down); break;
        case Qt::Key_Delete: clearSelection(); break;
        case Qt::Key_Backspace:
            if (m_model->flags(currentIndex()) & Qt::ItemIsEditable) edit(currentIndex(), AnyKeyPressed, nullptr);
            break;
        default: handled = false;
        }
    }
    if (!handled) {
        if (e->key() >= Qt::Key_Left && e->key() <= Qt::Key_PageDown) m_tabStart = -1;
        if (!ctrl && !e->text().isEmpty() && e->text().at(0).isPrint() && currentIndex().isValid()
            && !(m_model->flags(currentIndex()) & Qt::ItemIsEditable))
            emit status(QStringLiteral("「%1」是只读的").arg(JournalModel::columns()[currentIndex().column()].title), true);
        QTableView::keyPressEvent(e);
    }
    if (state() == EditingState) Trace::nav.armed = false;
    else Trace::key.armed = false;
}

void JournalView::mousePressEvent(QMouseEvent* e)
{
    m_tabStart = -1;
    const QModelIndex i = indexAt(e->pos());
    if (e->button() == Qt::LeftButton && i.isValid() && i == currentIndex() && e->pos().x() >= visualRect(i).right() - 16
        && (JournalModel::columns()[i.column()].kind == Kind::Choice || JournalModel::columns()[i.column()].kind == Kind::Lookup)) {
        m_wantList = true;   // the active cell's ▾
        edit(i, EditKeyPressed, nullptr);
        return;
    }
    QTableView::mousePressEvent(e);
}

void JournalView::paintEvent(QPaintEvent* e)
{
    QTableView::paintEvent(e);
    if (Trace::commit.armed) Trace::sample(QStringLiteral("commit→grid repainted"), Trace::commit.take());
    if (Trace::nav.armed) Trace::sample(QStringLiteral("nav key→grid repainted"), Trace::nav.take());
}

void JournalView::closeEditor(QWidget* editor, QAbstractItemDelegate::EndEditHint hint)
{
    QTableView::closeEditor(editor, QAbstractItemDelegate::NoHint);
    if (hint == QAbstractItemDelegate::SubmitModelCache) navigate(Down);   // picked in a drop-down
}
