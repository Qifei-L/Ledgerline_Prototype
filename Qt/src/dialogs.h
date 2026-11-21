#pragma once
// 核销分录 (BC Apply Customer Entries, from a journal line) and 预览过账 (the posting preview's ledgers, one tab each).
#include <QDialog>
#include <QJsonArray>
#include <QJsonObject>

class QLabel;
class QTableWidget;

class ApplyDialog : public QDialog {
    Q_OBJECT
public:
    struct Pick {
        int entryNo;
        QString documentNo;
        double remaining;   // absolute
        double amount;      // 本次核销, absolute; 0 = not applied
        bool wasMarked;     // marked with this line's Applies-to ID before the dialog opened
    };
    ApplyDialog(const QJsonObject& data, const QString& appliesToDocNo, QWidget* parent);
    QVector<Pick> picks() const;

private:
    void updateTotal();
    QTableWidget* m_table;
    QLabel* m_total;
    bool m_filling = false;
};

class PreviewDialog : public QDialog {
    Q_OBJECT
public:
    PreviewDialog(const QJsonArray& tables, const QString& title, QWidget* parent);
};
