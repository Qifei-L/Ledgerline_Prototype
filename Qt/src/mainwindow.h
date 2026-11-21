#pragma once
// 收款日记账 (BC Cash Receipt Journal) as a local sheet: edits stay here until 保存 (Ctrl+S) sends the batch in one call.
#include "editors.h"
#include "model.h"

#include <QHash>
#include <QMainWindow>
#include <functional>

class Api;
class JournalModel;
class JournalView;
class QComboBox;
class QLabel;

class MainWindow : public QMainWindow {
    Q_OBJECT
public:
    explicit MainWindow(const QString& apiBase);

protected:
    void closeEvent(QCloseEvent* e) override;

private:
    void loadBatches();
    void loadBanks();
    void loadLines(std::function<void()> then = {});
    void prefetch(const QString& type);
    void fetchOpenDocs(const QString& customerNo, std::function<void(const QVector<OpenDoc>&)> then = {});
    void lookup(const LookupSpec& spec, LookupEditor* editor);
    void save(std::function<void()> then = {});
    void maybeSave(std::function<void()> then);   // unsaved changes: 保存 / 不保存 / 取消
    void deleteRows();
    void applyEntries();
    void preview();
    void post();
    void updateFooter();
    void updateSelectionStats();
    void updateTitle();
    void setStatus(const QString& text, bool error);

    Api* m_api;
    JournalModel* m_model;
    JournalView* m_view;
    QComboBox* m_batch;
    QComboBox* m_bank;
    QLabel* m_status;
    QLabel* m_sel;
    QLabel* m_footer;
    QString m_loadedBatch;
    bool m_saving = false;
    bool m_closing = false;
    QHash<QString, QVector<LookupEditor::Item>> m_cache;
};
