#include "mainwindow.h"
#include "trace.h"

#include <QApplication>
#include <QFont>
#include <QStyleFactory>

int main(int argc, char* argv[])
{
    QApplication app(argc, argv);
    QApplication::setStyle(QStyleFactory::create("Fusion"));
    QFont f(QStringLiteral("Microsoft YaHei UI"), 9);
    QApplication::setFont(f);
    app.setStyleSheet(
        "QTableView { gridline-color: #d6d9de; selection-background-color: #dcebff; selection-color: black; }"
        "QHeaderView::section { background: #eef1f5; border: none; border-right: 1px solid #d6d9de; border-bottom: 1px solid #c3c8d0; padding: 3px 4px; }");

    QString api = QStringLiteral("http://localhost:5187");
    const QStringList args = app.arguments();
    for (int i = 1; i < args.size(); ++i) {
        if (args[i] == "--api" && i + 1 < args.size()) api = args[++i];
        else if (args[i].startsWith("--api=")) api = args[i].mid(6);
    }
    Trace::log(QStringLiteral("start, api %1").arg(api));
    QObject::connect(&app, &QApplication::aboutToQuit, [] { Trace::summary(); });

    MainWindow w(api);
    w.show();
    return app.exec();
}
