#include "calibration/managed_probe_guard.h"
#include <iostream>
#include <limits>
#include <stdexcept>
using namespace wavesync::calibration;
int main(){try{
    for(float value:{-100.f,-1.f,-.02f,-.01f,0.f,.01f,.02f,1.f,100.f}){
        const auto bounded=bounded_probe_input(value);
        if(!std::isfinite(bounded)||std::abs(bounded)>test_amplitude)throw std::runtime_error("amplitude ceiling");
        if(std::abs(value)<=test_amplitude&&value!=bounded)throw std::runtime_error("probe waveform changed");
    }
    if(bounded_probe_input(std::numeric_limits<float>::quiet_NaN())!=0||
       bounded_probe_input(std::numeric_limits<float>::infinity())!=0)throw std::runtime_error("nonfinite sample");
    std::cout<<"Managed probe guard checks passed\n";
}catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}}
