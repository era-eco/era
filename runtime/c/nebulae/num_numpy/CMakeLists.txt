# The CLI opts in to this provider. The core runtime never links BLAS or LAPACK.
find_path(ERA_CBLAS_INCLUDE_DIR cblas.h PATH_SUFFIXES openblas openblas-pthread)
find_library(ERA_OPENBLAS_LIBRARY NAMES openblas)
find_path(ERA_LAPACKE_INCLUDE_DIR lapacke.h)
find_library(ERA_LAPACKE_LIBRARY NAMES lapacke)
if(NOT ERA_CBLAS_INCLUDE_DIR OR NOT ERA_OPENBLAS_LIBRARY OR
   NOT ERA_LAPACKE_INCLUDE_DIR OR NOT ERA_LAPACKE_LIBRARY)
    message(FATAL_ERROR "ERA_NUMPY_OPENBLAS requires OpenBLAS and LAPACKE development files")
endif()

add_library(era_num_numpy STATIC num_numpy.c)
target_include_directories(era_num_numpy PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}")
target_include_directories(era_num_numpy SYSTEM PRIVATE
    "${ERA_CBLAS_INCLUDE_DIR}" "${ERA_LAPACKE_INCLUDE_DIR}")
target_compile_options(era_num_numpy PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
target_link_libraries(era_num_numpy PUBLIC era_erab
    "${ERA_LAPACKE_LIBRARY}" "${ERA_OPENBLAS_LIBRARY}")

target_compile_definitions(era-c PRIVATE ERA_NUMPY_OPENBLAS=1)
target_link_libraries(era-c PRIVATE era_num_numpy)

if(BUILD_TESTING)
    add_executable(test_num_numpy ../../tests/test_num_numpy.c)
    target_compile_options(test_num_numpy PRIVATE ${ERA_C_WARNINGS} ${ERA_SANITIZE_FLAGS})
    target_link_libraries(test_num_numpy PRIVATE era_num_numpy)
    add_test(NAME num_numpy COMMAND test_num_numpy)
    set_tests_properties(num_numpy PROPERTIES ENVIRONMENT "OPENBLAS_NUM_THREADS=1")
endif()
