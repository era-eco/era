cmake_minimum_required(VERSION 3.16)
project(era_c_runtime LANGUAGES C)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_C_EXTENSIONS OFF)

option(ERA_SANITIZE "Enable AddressSanitizer and UndefinedBehaviorSanitizer" OFF)
option(ERA_TSAN "Enable ThreadSanitizer" OFF)
option(ERA_COMPUTED_GOTO "Enable computed-goto dispatch on GCC/Clang" ON)
option(ERA_NUMPY_OPENBLAS "Build native num.numpy with OpenBLAS and LAPACKE" OFF)
option(ERA_NUMPY_OPENBLAS_SHARED "Build standalone num.numpy shared library" OFF)

if(ERA_SANITIZE AND ERA_TSAN)
    message(FATAL_ERROR "ERA_SANITIZE and ERA_TSAN cannot be enabled at the same time.")
endif()

set(ERA_C_WARNINGS -Wall -Wextra -Werror)
set(ERA_SANITIZE_FLAGS "")
if(ERA_SANITIZE)
    set(ERA_SANITIZE_FLAGS -fsanitize=address,undefined -fno-omit-frame-pointer -g)
elseif(ERA_TSAN)
    set(ERA_SANITIZE_FLAGS -fsanitize=thread -fno-omit-frame-pointer -g)
endif()

find_package(Threads REQUIRED)

add_library(era_erab STATIC
    src/erab_reader.c
    src/erab_validator.c
    src/gc.c
    src/gc_gen.c
    src/isolate.c
    src/nebula_abi.c
    src/vm.c
)
target_include_directories(era_erab
    PUBLIC
        "${CMAKE_CURRENT_SOURCE_DIR}/include"
    PRIVATE
        "${CMAKE_CURRENT_SOURCE_DIR}/src"
)
target_compile_options(era_erab PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
if(ERA_COMPUTED_GOTO AND CMAKE_C_COMPILER_ID MATCHES "GNU|Clang")
    target_compile_definitions(era_erab PRIVATE ERA_USE_COMPUTED_GOTO)
endif()
target_link_options(era_erab PUBLIC ${ERA_SANITIZE_FLAGS})
target_link_libraries(era_erab PUBLIC Threads::Threads)
set_target_properties(era_erab PROPERTIES POSITION_INDEPENDENT_CODE ON)
if(UNIX)
    target_compile_definitions(era_erab PUBLIC ERA_ENABLE_DLOPEN=1)
    target_link_libraries(era_erab PUBLIC m ${CMAKE_DL_LIBS})
endif()

add_executable(era-c
    src/era_c.c
)
target_link_libraries(era-c PRIVATE era_erab)
target_include_directories(era-c PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
target_compile_options(era-c PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
target_link_options(era-c PRIVATE ${ERA_SANITIZE_FLAGS})

include(CTest)
if(BUILD_TESTING)
    add_executable(test_erab_reader tests/test_erab_reader.c)
    target_link_libraries(test_erab_reader PRIVATE era_erab)
    target_include_directories(test_erab_reader PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_erab_reader PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_erab_reader PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME erab_reader COMMAND test_erab_reader)

    add_executable(test_erab_validator tests/test_erab_validator.c)
    target_link_libraries(test_erab_validator PRIVATE era_erab)
    target_include_directories(test_erab_validator PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_erab_validator PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_erab_validator PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME erab_validator COMMAND test_erab_validator)

    add_executable(test_cli tests/test_cli.c)
    target_link_libraries(test_cli PRIVATE era_erab)
    target_include_directories(test_cli PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_cli PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_cli PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME era_c_cli COMMAND test_cli $<TARGET_FILE:era-c>)

    add_executable(test_vm_gc
        tests/test_vm_gc.c
        nebulae/echo_native/echo_native.c
    )
    target_link_libraries(test_vm_gc PRIVATE era_erab)
    target_include_directories(test_vm_gc PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_vm_gc PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_vm_gc PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME vm_gc COMMAND test_vm_gc)

    add_executable(test_gc_gen tests/test_gc_gen.c)
    target_link_libraries(test_gc_gen PRIVATE era_erab)
    target_include_directories(test_gc_gen PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_gc_gen PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_gc_gen PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME gc_gen COMMAND test_gc_gen)

    add_executable(test_isolate tests/test_isolate.c)
    target_link_libraries(test_isolate PRIVATE era_erab)
    target_include_directories(test_isolate PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_isolate PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_isolate PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME isolate COMMAND test_isolate)

    add_executable(test_nebula_abi
        tests/test_nebula_abi.c
        nebulae/echo_native/echo_native.c
    )
    target_link_libraries(test_nebula_abi PRIVATE era_erab)
    target_include_directories(test_nebula_abi PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_nebula_abi PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_nebula_abi PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME nebula_abi COMMAND test_nebula_abi)

    add_executable(test_v17_float32 tests/test_v17_float32.c)
    target_link_libraries(test_v17_float32 PRIVATE era_erab)
    target_include_directories(test_v17_float32 PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_v17_float32 PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_v17_float32 PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME v17_float32 COMMAND test_v17_float32)

    add_executable(test_diag_parity tests/test_diag_parity.c)
    target_link_libraries(test_diag_parity PRIVATE era_erab)
    target_include_directories(test_diag_parity PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    target_compile_options(test_diag_parity PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_options(test_diag_parity PRIVATE ${ERA_SANITIZE_FLAGS})
    add_test(NAME diag_parity COMMAND test_diag_parity)

    if(UNIX)
        add_library(ext_nebula_sample SHARED tests/ext_nebula_sample.c)
        set_target_properties(ext_nebula_sample PROPERTIES
            C_VISIBILITY_PRESET hidden
            POSITION_INDEPENDENT_CODE ON
        )
        target_include_directories(ext_nebula_sample PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/include")
        target_compile_options(ext_nebula_sample PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
        target_link_options(ext_nebula_sample PRIVATE ${ERA_SANITIZE_FLAGS})

        add_library(ext_nebula_bad_abi SHARED tests/ext_nebula_bad_abi.c)
        set_target_properties(ext_nebula_bad_abi PROPERTIES
            C_VISIBILITY_PRESET hidden
            POSITION_INDEPENDENT_CODE ON
        )
        target_include_directories(ext_nebula_bad_abi PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/include")
        target_compile_options(ext_nebula_bad_abi PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
        target_link_options(ext_nebula_bad_abi PRIVATE ${ERA_SANITIZE_FLAGS})

        add_executable(test_nebula_dynamic tests/test_nebula_dynamic.c)
        target_link_libraries(test_nebula_dynamic PRIVATE era_erab)
        target_include_directories(test_nebula_dynamic PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
        target_compile_options(test_nebula_dynamic PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
        target_link_options(test_nebula_dynamic PRIVATE ${ERA_SANITIZE_FLAGS})
        add_test(
            NAME nebula_dynamic
            COMMAND test_nebula_dynamic $<TARGET_FILE:ext_nebula_sample> $<TARGET_FILE:ext_nebula_bad_abi>
        )
    endif()
endif()

if(ERA_NUMPY_OPENBLAS OR ERA_NUMPY_OPENBLAS_SHARED)
    add_subdirectory(nebulae/num_numpy)
endif()
