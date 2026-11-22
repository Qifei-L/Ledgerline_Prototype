#pragma once
// The journal grid with Excel's keys: click / drag / Shift / Ctrl select, typing replaces (Enter mode), F2 edits (Edit mode),
// Enter down (back to the column a Tab run started from), Tab right, arrows move, Delete clears, Ctrl+C / X / V as tab-separated
// text, Ctrl+Z undo, Ctrl+- deletes rows, Ctrl+S saves.
#include <QTableView>

class JournalModel;

class JournalView : public QTableView {
    Q_OBJECT
public:
    enum Dir { Down, Up, Right, Left, ArrowDown, ArrowUp, ArrowRight, ArrowLeft };
    JournalView(JournalModel* model, QWidget* parent = nullptr);

    QAbstractItemView::EditTrigger lastTrigger() const { return m_lastTrigger; }
    bool takeWantList() { const bool w = m_wantList; m_wantList = false; return w; }
    void navigate(Dir d);
    void goTo(int row, int col);
    int firstEditableColumn() const;
    QVector<int> selectedRowList() const;
    void copySelection();
    void cutSelection();
    void paste();
    void clearSelection();

signals:
    void deleteRowsRequested();
    void saveRequested();
    void status(const QString& text, bool error);

protected:
    bool edit(const QModelIndex& index, EditTrigger trigger, QEvent* event) override;
    void keyPressEvent(QKeyEvent* e) override;
    void mousePressEvent(QMouseEvent* e) override;
    void keyboardSearch(const QString&) override {}
    void paintEvent(QPaintEvent* e) override;
    void closeEditor(QWidget* editor, QAbstractItemDelegate::EndEditHint hint) override;

private:
    bool editableAt(int col) const;
    QVector<int> visibleColumns() const;

    JournalModel* m_model;
    EditTrigger m_lastTrigger = NoEditTriggers;
    int m_tabStart = -1;
    bool m_wantList = false;   // the next editor opens its list (Alt+Down, or a click on the active cell's ▾)   // the column a Tab run started from: Enter returns there (Excel)
};
