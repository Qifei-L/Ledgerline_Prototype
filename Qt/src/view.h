#pragma once
// The journal grid: click = current cell, typing edits at once, F2 / Enter edit, Enter / Tab commit and move to the next
// editable cell (past the last one: a new line, created on the server only when something is typed), Shift+Tab back,
// Esc cancels, arrows move, Delete deletes the line (with a confirm), Insert adds one.
#include <QTableView>

class JournalModel;

class JournalView : public QTableView {
    Q_OBJECT
public:
    JournalView(JournalModel* model, QWidget* parent = nullptr);

    QAbstractItemView::EditTrigger lastTrigger() const { return m_lastTrigger; }
    void moveNext();
    void movePrev();
    void moveVertical(int by);
    void goTo(int row, int col);
    int firstEditableColumn() const;

signals:
    void deleteRequested();
    void insertRequested();

protected:
    bool edit(const QModelIndex& index, EditTrigger trigger, QEvent* event) override;
    void keyPressEvent(QKeyEvent* e) override;
    void keyboardSearch(const QString&) override {}
    void paintEvent(QPaintEvent* e) override;
    void currentChanged(const QModelIndex& current, const QModelIndex& previous) override;
    void closeEditor(QWidget* editor, QAbstractItemDelegate::EndEditHint hint) override;

private:
    bool editableAt(int col) const;

    JournalModel* m_model;
    EditTrigger m_lastTrigger = NoEditTriggers;
};
