#pragma once
// Cell editors. LookupEditor: a plain cell editor with Excel AutoComplete (number, name, pinyin initials); the list appears only on
// Alt+Down or the active cell's ▾ (Excel data validation), and never takes focus, so focus stays in the grid.
// Delegate: creates the editors, fills them once (a later dataChanged never overwrites what the user is typing), and turns
// Enter / Tab / Shift+Tab / Esc / Up / Down into commit + move.
#include <QLineEdit>
#include <QPointer>
#include <QStyledItemDelegate>
#include <functional>

class QFrame;
class QLabel;
class QTreeWidget;
class JournalModel;
class JournalView;
struct LookupSpec;

class LookupEditor : public QLineEdit {
    Q_OBJECT
public:
    struct Item { QString value, label, alias = {}; };   // alias: pinyin initials
    explicit LookupEditor(QWidget* parent);
    ~LookupEditor() override;

    void setItems(const QVector<Item>& items);
    void setLoading() { m_loading = true; }
    void openPopup(bool all);     // the list: every item, else filtered by what was typed
    bool popupVisible() const;
    void acceptCurrent();          // Enter / Tab: the highlighted match becomes the text
    QString resolved() const;      // what to commit: an exact or the only match, else the text as typed

signals:
    void picked();                 // clicked in the drop-down

protected:
    void keyPressEvent(QKeyEvent* e) override;
    void showEvent(QShowEvent* e) override;
    void hideEvent(QHideEvent* e) override;

private:
    void onEdited(const QString& text);
    void refilter();
    void place();
    void step(int by);
    QVector<int> matches(const QString& text) const;

    QVector<Item> m_items;
    QVector<int> m_shown;
    bool m_loading = false;
    bool m_wantPopup = false;
    bool m_all = false;
    QString m_typed;
    QPointer<QFrame> m_popup;
    QTreeWidget* m_list = nullptr;
    QLabel* m_count = nullptr;
};

class Delegate : public QStyledItemDelegate {
    Q_OBJECT
public:
    using LookupFn = std::function<void(const LookupSpec&, LookupEditor*)>;
    Delegate(JournalModel* model, JournalView* view, LookupFn lookup);

    QWidget* createEditor(QWidget* parent, const QStyleOptionViewItem& opt, const QModelIndex& index) const override;
    void setEditorData(QWidget* editor, const QModelIndex& index) const override;
    void setModelData(QWidget* editor, QAbstractItemModel* model, const QModelIndex& index) const override;
    void paint(QPainter* p, const QStyleOptionViewItem& opt, const QModelIndex& index) const override;

protected:
    bool eventFilter(QObject* obj, QEvent* ev) override;

private:
    JournalModel* m_model;
    JournalView* m_view;
    LookupFn m_lookup;
};
