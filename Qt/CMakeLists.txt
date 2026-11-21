cmake_minimum_required(VERSION 3.21)
project(LedgerlineQtReceipt LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_AUTOMOC ON)

find_package(Qt6 REQUIRED COMPONENTS Widgets Network)

add_executable(ledgerline_qt_receipt WIN32
    src/main.cpp
    src/trace.h src/trace.cpp
    src/api.h src/api.cpp
    src/model.h src/model.cpp
    src/editors.h src/editors.cpp
    src/view.h src/view.cpp
    src/dialogs.h src/dialogs.cpp
    src/mainwindow.h src/mainwindow.cpp
)
target_link_libraries(ledgerline_qt_receipt PRIVATE Qt6::Widgets Qt6::Network)
