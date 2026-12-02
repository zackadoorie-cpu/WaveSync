#include "calibration/measurement_window.h"
#include "calibration/render_probe.h"
#include <iostream>
#include <stdexcept>
using namespace wavesync::calibration;
void check(bool b,const char* msg){if(!b)throw std::runtime_error(msg);}
int main(){try{
    constexpr uint64_t origin=100000000,marker=origin+1000000;
    for(unsigned rate:{8000u,44100u,48000u,96000u}){
        std::vector<float> data(size_t(rate)*3);
        const auto start=rate/10+rate/5;
        for(unsigned i=0;i<rate/10;++i)data[start+i]=render_probe_sample(rate/4+i,rate)*5;
        auto window=aligned_window(data,rate,origin,marker);
        check(window.has_value(),"aligned window");
        auto result=detect(*window,0,max_lag_samples);
        check(result&&std::abs(int(result->lag_samples)-1600)<=2,"200 ms synthetic arrival");
        check(!aligned_window(data,rate,origin,origin-1),"marker before capture");
        check(!aligned_window(std::span<const float>(data.data(),100),rate,origin,marker),"short capture rejected");
        data[rate/10]=1.f;check(!aligned_window(data,rate,origin,marker),"clipping rejected");
    }
    check(packet_contiguous(origin,origin+100000,50,530,480,48000),"valid timestamp and position");
    check(!packet_contiguous(origin,origin+100000,50,531,480,48000),"position gap");
    check(!packet_contiguous(origin,origin+500000,50,530,480,48000),"timestamp drift");
    std::cout<<"Measurement window checks passed\n";
}catch(const std::exception&e){std::cerr<<e.what()<<"\n";return 1;}}
