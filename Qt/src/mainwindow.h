#pragma once
// 收款日记账 (BC Cash Receipt Journal): batch picker, actions, the grid, totals and a save status.
#include "editors.h"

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

private:
    using Done = std::function<void(const QString& error)>;
    using Step = std::function<void(Done)>;

    void loadBatches();
    void loadBanks();
    void prefetch(const QString& type);
    void lookup(const LookupSpec& spec, LookupEditor* editor);
    void newLine();
    void deleteLine();
    void applyEntries();
    void preview();
    void post();
    void updateFooter();
    void setStatus(const QString& text, bool error);
    void reloadKeepingPlace(std::function<void()> then = {});
    void runSteps(QVector<Step> steps, Done done);

    Api* m_api;
    JournalModel* m_model;
    JournalView* m_view;
    QComboBox* m_batch;
    QComboBox* m_bank;
    QLabel* m_status;
    QLabel* m_footer;
    QHash<QString, QVector<LookupEditor::Item>> m_cache;
};
